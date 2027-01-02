using ReceiptFlow.LocalAccess;
using Xunit;

public class SessionTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock clock = new();
    private readonly string key = new('b', 64);

    [Fact]
    public void OwnerSessionsAreIndependentAndRevocable()
    {
        var sessions = new LocalSessions(key, clock);
        var a = sessions.Start("A")!;
        var b = sessions.Start("B")!;
        Assert.Null(sessions.Start("Processor"));
        Assert.NotEqual(a, b);
        Assert.Equal(Access.Allowed, sessions.Check(a, false, out var owner));
        Assert.Equal("A", owner);
        sessions.End(a);
        Assert.Equal(Access.Unauthorized, sessions.Check(a, false, out _));
        Assert.Equal(Access.Allowed, sessions.Check(b, false, out owner));
        Assert.Equal("B", owner);
        clock.Now = clock.Now.AddMinutes(30);
        Assert.Equal(Access.Unauthorized, sessions.Check(b, false, out _));
    }

    [Fact]
    public void DeniesSwappedAndInvalidIdentities()
    {
        var sessions = new LocalSessions(key, clock);
        Assert.Equal(Access.Allowed, sessions.Check(key, true, out _));
        Assert.Equal(Access.Forbidden, sessions.Check(key, false, out _));
        Assert.Equal(Access.Forbidden, sessions.Check(sessions.Start("A"), true, out var owner));
        Assert.Null(owner);
        Assert.Equal(Access.Unauthorized, sessions.Check(null, false, out _));
        Assert.Equal(Access.Unauthorized, sessions.Check("unknown", true, out _));
    }

    [Theory]
    [InlineData("WEBSITE_SITE_NAME", "app")]
    [InlineData("WEBSITE_INSTANCE_ID", "instance")]
    [InlineData("CONTAINER_APP_NAME", "deployed")]
    [InlineData("AZURE_FUNCTIONS_ENVIRONMENT", "Production")]
    [InlineData("RF_LOCAL", "")]
    [InlineData("RF_PROCESSOR_KEY", "")]
    public void RefusesInvalidEnvironment(string name, string value)
    {
        var env = new Dictionary<string, string> {
            ["RF_LOCAL"] = "loopback-only", ["AZURE_FUNCTIONS_ENVIRONMENT"] = "Development",
            ["RF_PROCESSOR_KEY"] = key
        };
        Assert.Equal(key, LocalEnvironment.RequireProcessorKey(k => env.GetValueOrDefault(k)));
        env[name] = value;
        Assert.Throws<InvalidOperationException>(() => LocalEnvironment.RequireProcessorKey(k => env.GetValueOrDefault(k)));
    }
}
