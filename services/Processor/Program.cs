using System.Net;
using System.Net.Http.Headers;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ReceiptFlow.LocalAccess;

var key = LocalEnvironment.RequireProcessorKey(Environment.GetEnvironmentVariable);
var builder = FunctionsApplication.CreateBuilder(args);
builder.Services.AddSingleton(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
{
    BaseAddress = new Uri("http://receipts/api/local/"),
    DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", key) },
    Timeout = TimeSpan.FromSeconds(10)
});
builder.Build().Run();

public sealed class Readiness(HttpClient receipts)
{
    [Function("LocalReadiness")]
    public async Task<HttpResponseData> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "local/ready")] HttpRequestData request,
        CancellationToken cancellation)
    {
        var ready = false;
        try
        {
            using var storage = await receipts.GetAsync("internal/ready", cancellation);
            using var boundary = await receipts.GetAsync("workspace", cancellation);
            ready = storage.StatusCode == HttpStatusCode.OK && boundary.StatusCode == HttpStatusCode.Forbidden;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Receipts may still be starting.
        }
        var status = ready ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
        var response = request.CreateResponse(status);
        response.Headers.Add("Cache-Control", "no-store");
        response.Headers.Add("X-Request-Id", request.FunctionContext.InvocationId.Replace("-", ""));
        await response.WriteAsJsonAsync(new { ready });
        return response;
    }
}
