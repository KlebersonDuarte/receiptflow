using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using ReceiptFlow.LocalAccess;

public sealed class ProcessReceipt(HttpClient receipts, ILogger<ProcessReceipt> log)
{
    const string Jobs = "/api/v1/internal/jobs/";

    // The isolated Functions HTTP binding needs a known Content-Length.
    async Task<HttpResponseMessage> Post<T>(string path, T body, CancellationToken cancellation)
    {
        using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, JsonSerializerOptions.Web));
        content.Headers.ContentType = new("application/json");
        return await receipts.PostAsync(path, content, cancellation);
    }

    [Function("ProcessReceipt")]
    public async Task Run([QueueTrigger("receiptflow-work", Connection = "RF_JOBS")] string message,
        CancellationToken cancellation)
    {
        var dispatch = JsonSerializer.Deserialize<Dispatch>(message, JsonSerializerOptions.Web);
        using var response = await Post(Jobs + "claim", dispatch, cancellation);
        if (Obsolete(response) || response.StatusCode == HttpStatusCode.NoContent) return;
        response.EnsureSuccessStatusCode();
        var lease = await response.Content.ReadFromJsonAsync<Lease>(cancellation) ?? throw new InvalidDataException();
        var claim = lease.Claim;
        using var source = await Post(Jobs + "source", claim, cancellation);
        if (Obsolete(source)) return;
        source.EnsureSuccessStatusCode();
        var input = await source.Content.ReadAsByteArrayAsync(cancellation);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(TimeSpan.FromSeconds(36));
        string result;
        try
        {
            if (!await Renew(claim, cancellation)) return;
            log.LogInformation("Starting isolated validation on attempt {Attempt}", lease.Attempt);
            var parsing = Validate(input, budget.Token);
            using var interval = new PeriodicTimer(TimeSpan.FromSeconds(15));
            while (await Task.WhenAny(parsing, interval.WaitForNextTickAsync(budget.Token).AsTask()) != parsing)
            {
                if (!await Renew(claim, budget.Token)) return;
            }
            result = await parsing;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { result = "parserTimeout"; }
        catch (Exception ex) when (ex is IOException or SocketException) { result = "temporary"; }
        finally { await budget.CancelAsync(); }

        using var done = result == "validated"
            ? await Post("internal/validated", claim, cancellation)
            : await Post(Jobs + "fail", new Failure(claim, result), cancellation);
        if (!Obsolete(done)) done.EnsureSuccessStatusCode();
    }

    static bool Obsolete(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict;

    async Task<bool> Renew(Claim claim, CancellationToken cancellation)
    {
        using var response = await Post(Jobs + "renew", claim, cancellation);
        if (Obsolete(response)) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    static async Task<string> Validate(byte[] input, CancellationToken cancellation)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint("/ipc/validate.sock"), cancellation);
        using var stream = new NetworkStream(socket);
        await stream.WriteAsync(input, cancellation);
        socket.Shutdown(SocketShutdown.Send);
        var buffer = new byte[32];
        var count = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, cancellation);
        var code = Encoding.ASCII.GetString(buffer, 0, count);
        return code is "validated" or "corrupt" or "encrypted" or "unsafe" or "tooManyPages" or "pixelLimit"
            or "parserTimeout" or "memoryLimit" or "unsupported" ? code : "temporary";
    }
}
