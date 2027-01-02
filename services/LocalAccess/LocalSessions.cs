using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace ReceiptFlow.LocalAccess;

public enum Access { Unauthorized, Forbidden, Allowed }

public sealed class LocalSessions(string processorKey, TimeProvider clock)
{
    private sealed record Session(string Owner, DateTimeOffset ExpiresAt);
    private readonly ConcurrentDictionary<string, Session> sessions = new();

    public string? Start(string owner)
    {
        if (owner is not ("A" or "B")) return null;
        var now = clock.GetUtcNow();
        foreach (var pair in sessions)
            if (pair.Value.ExpiresAt <= now) sessions.TryRemove(pair.Key, out _);

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        sessions[token] = new Session(owner, now.AddMinutes(30));
        return token;
    }

    public Access Check(string? token, bool processor, out string? owner)
    {
        owner = null;
        if (string.IsNullOrEmpty(token)) return Access.Unauthorized;
        if (token == processorKey) return processor ? Access.Allowed : Access.Forbidden;
        if (!sessions.TryGetValue(token, out var session)) return Access.Unauthorized;
        if (session.ExpiresAt <= clock.GetUtcNow())
        {
            End(token);
            return Access.Unauthorized;
        }
        if (processor) return Access.Forbidden;
        owner = session.Owner;
        return Access.Allowed;
    }

    public void End(string token) => sessions.TryRemove(token, out _);
}
