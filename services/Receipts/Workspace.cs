using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using ReceiptFlow.LocalAccess;

namespace ReceiptFlow.Receipts;

public sealed class Workspace(LocalSessions sessions, StorageProbe storage, ILogger<Workspace> log)
{
    [Function("LocalSignIn")]
    public Task<HttpResponseData> Start(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "local/session/{alias}")] HttpRequestData request,
        string alias)
    {
        if (!request.Headers.TryGetValues("X-ReceiptFlow-Local", out var values) || !values.SequenceEqual(["1"]))
            return Reply(request, HttpStatusCode.Forbidden, new { code = "localOnly" });

        var token = sessions.Start(alias);
        return token is null
            ? Reply(request, HttpStatusCode.BadRequest, new { code = "unknownProfile" })
            : Reply(request, HttpStatusCode.OK, new { token, expiresIn = 1800 });
    }

    [Function("LocalWorkspace")]
    public Task<HttpResponseData> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "local/workspace")] HttpRequestData request)
    {
        var access = sessions.Check(Bearer(request), false, out var owner);
        return access == Access.Allowed
            ? Reply(request, HttpStatusCode.OK, new { owner })
            : Deny(request, access);
    }

    [Function("LocalSignOut")]
    public Task<HttpResponseData> End(
        [HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "local/session")] HttpRequestData request)
    {
        var token = Bearer(request);
        var access = sessions.Check(token, false, out _);
        if (access != Access.Allowed) return Deny(request, access);
        sessions.End(token!);
        return Reply(request, HttpStatusCode.OK, new { signedOut = true });
    }

    [Function("LocalProcessorAccess")]
    public async Task<HttpResponseData> Probe(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "local/internal/ready")] HttpRequestData request,
        CancellationToken cancellation)
    {
        var access = sessions.Check(Bearer(request), true, out _);
        if (access != Access.Allowed) return await Deny(request, access);
        try
        {
            await storage.InitializeAsync(cancellation);
            return await Reply(request, HttpStatusCode.OK, new { ready = true });
        }
        catch (Azure.RequestFailedException)
        {
            return await Reply(request, HttpStatusCode.ServiceUnavailable, new { code = "storageUnavailable" });
        }
    }

    internal static string? Bearer(HttpRequestData request)
    {
        if (!request.Headers.TryGetValues("Authorization", out var values)) return null;
        var headers = values.ToArray();
        return headers.Length == 1 && headers[0].StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? headers[0][7..] : null;
    }

    private Task<HttpResponseData> Deny(HttpRequestData request, Access access) =>
        access == Access.Forbidden
            ? Reply(request, HttpStatusCode.Forbidden, new { code = "accessDenied" })
            : Reply(request, HttpStatusCode.Unauthorized, new { code = "signInRequired" });

    private async Task<HttpResponseData> Reply(HttpRequestData request, HttpStatusCode status, object body)
    {
        var id = request.FunctionContext.InvocationId.Replace("-", "");
        log.LogInformation("Request {RequestId} completed with status {Status}", id, (int)status);
        var response = request.CreateResponse(status);
        response.Headers.Add("Cache-Control", "no-store");
        response.Headers.Add("X-Request-Id", id);
        if (status == HttpStatusCode.Unauthorized) response.Headers.Add("WWW-Authenticate", "Bearer");
        await response.WriteAsJsonAsync(body);
        return response;
    }
}
