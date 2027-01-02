using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Azure;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using ReceiptFlow.LocalAccess;

namespace ReceiptFlow.Receipts;

public sealed class Endpoints(ReceiptStore store, LocalSessions sessions)
{
    static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 8
    };

    static string? Header(HttpRequestData request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    static string Media(HttpRequestData request) =>
        Header(request, "Content-Type")?.Split(';')[0].Trim().ToLowerInvariant() ?? "";

    static async Task<byte[]> Bytes(HttpRequestData request, int limit)
    {
        using var data = new MemoryStream();
        var buffer = new byte[65536];
        int count;
        while ((count = await request.Body.ReadAsync(buffer)) != 0)
        {
            if (data.Length + count > limit) throw new ApiError(413, "tooLarge");
            data.Write(buffer, 0, count);
        }
        if (data.Length == 0) throw new ApiError(400, "emptyBody");
        return data.ToArray();
    }

    static async Task<T> Parse<T>(HttpRequestData request) where T : class
    {
        if (Media(request) != "application/json") throw new ApiError(415, "unsupportedType");
        var data = await Bytes(request, 16384);
        using var json = JsonDocument.Parse(data);
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            json.RootElement.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Null))
            throw new ApiError(400, "invalidBody");
        return json.RootElement.Deserialize<T>(Strict) ?? throw new ApiError(400, "invalidBody");
    }

    static HttpResponseData Response(HttpRequestData request, int status)
    {
        var response = request.CreateResponse((HttpStatusCode)status);
        response.Headers.Add("Cache-Control", "no-store");
        response.Headers.Add("X-Request-Id", request.FunctionContext.InvocationId.Replace("-", ""));
        if (status == 401) response.Headers.Add("WWW-Authenticate", "Bearer");
        return response;
    }

    static async Task<HttpResponseData> Json(HttpRequestData request, object data, int status = 200)
    {
        var response = Response(request, status);
        await response.WriteAsJsonAsync(data, status >= 400 ? "application/problem+json" : "application/json");
        return response;
    }

    async Task<HttpResponseData> Run(HttpRequestData request, bool processor, Func<string, Task<HttpResponseData>> action)
    {
        try
        {
            var access = sessions.Check(Workspace.Bearer(request), processor, out var alias);
            if (access == Access.Unauthorized) throw new ApiError(401, "signInRequired");
            if (access == Access.Forbidden) throw new ApiError(403, "accessDenied");
            return await action(processor ? "" : ReceiptStore.Owners[alias!]);
        }
        catch (Exception ex) when (ex is ApiError or JsonException or RequestFailedException)
        {
            var error = ex as ApiError ?? (ex is JsonException ?
                new ApiError(400, "invalidBody") : new ApiError(503, "storageUnavailable"));
            return await Json(request, new
            {
                type = "urn:receiptflow:" + error.Code, code = error.Code, status = error.Status,
                title = ((HttpStatusCode)error.Status).ToString(),
                requestId = request.FunctionContext.InvocationId.Replace("-", "")
            }, error.Status);
        }
    }

    [Function("SubmitReceipt")]
    public Task<HttpResponseData> Submit(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/receipts")] HttpRequestData request)
        => Run(request, false, async owner =>
        {
            var input = await Bytes(request, 4_000_000);
            var type = Media(request);
            var matches = type switch
            {
                "image/jpeg" => input.AsSpan().StartsWith(new byte[] { 255, 216, 255 }),
                "image/png" => input.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
                "application/pdf" => input.AsSpan().StartsWith("%PDF-"u8),
                _ => throw new ApiError(415, "unsupportedType")
            };
            if (!matches) throw new ApiError(422, "signatureMismatch");
            var (row, created) = await store.Accept(owner, input, type);
            var response = await Json(request, ReceiptStore.Tracking(row), created ? 202 : 200);
            response.Headers.Add("Location", "/api/v1/receipts/" + row.RowKey[2..]);
            return response;
        });

    [Function("SearchReceipts")]
    public Task<HttpResponseData> Search(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/receipts/search")] HttpRequestData request)
        => Run(request, false, async owner => await Json(request, await store.Search(owner, await Parse<HistoryQuery>(request))));

    [Function("Receipt")]
    public Task<HttpResponseData> Receipt(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", "delete", Route = "v1/receipts/{receiptId}")] HttpRequestData request,
        string receiptId) => Run(request, false, async owner =>
        {
            if (!Guid.TryParseExact(receiptId, "N", out _)) throw new ApiError(404, "notFound");
            if (request.Method == "DELETE")
            {
                await store.Remove(owner, receiptId, Header(request, "If-Match"));
                return Response(request, 204);
            }
            var row = await store.Get(owner, receiptId);
            var response = await Json(request, ReceiptStore.Detail(row));
            response.Headers.Add("ETag", ReceiptStore.Tag(row));
            return response;
        });

    [Function("ProcessorJobs")]
    public Task<HttpResponseData> Jobs(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/internal/jobs/{operation}")] HttpRequestData request,
        string operation) => Run(request, true, async _ =>
        {
            switch (operation)
            {
                case "claim":
                    var lease = await store.Start(await Parse<Dispatch>(request));
                    return lease == null ? Response(request, 204) : await Json(request, lease);
                case "renew":
                    return await Json(request, await store.Renew(await Parse<Claim>(request)));
                case "source":
                    var (type, bytes) = await store.Source(await Parse<Claim>(request));
                    var response = Response(request, 200);
                    response.Headers.Add("Content-Type", type);
                    response.Headers.Add("Content-Disposition", "attachment; filename=\"source\"");
                    response.Headers.Add("X-Content-Type-Options", "nosniff");
                    await response.Body.WriteAsync(bytes.ToMemory());
                    return response;
                case "fail":
                    var failure = await Parse<Failure>(request);
                    if (failure.Claim is null || failure.Code is not ("corrupt" or "encrypted" or "unsafe" or
                        "tooManyPages" or "pixelLimit" or "parserTimeout" or "memoryLimit" or "unsupported" or "temporary"))
                        throw new ApiError(400, "invalidFailure");
                    await store.Complete(failure.Claim, failure.Code);
                    return Response(request, 204);
                default: throw new ApiError(404, "notFound");
            }
        });

    // Local validation handoff until D3 has a real extraction proposal.
    [Function("LocalValidated")]
    public Task<HttpResponseData> Validated(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "local/internal/validated")] HttpRequestData request)
        => Run(request, true, async _ =>
        {
            await store.Complete(await Parse<Claim>(request), "validated");
            return Response(request, 204);
        });
}
