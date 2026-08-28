using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2, §5 — what must hold for every single request the client ever makes.
/// </summary>
public sealed class RequestPolicyTests
{
    [Fact]
    public async Task EveryRequestUsesTheGetMethod()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.All(world.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task EveryRequestTargetsAnAllowlistedEndpoint()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.All(
            world.Handler.Requests,
            r => Assert.True(RocketEndpoints.IsAllowed(r.Path), $"{r.Path} is outside the SPEC §5 allowlist"));
    }

    [Fact]
    public async Task EveryRequestCarriesTheAuthTokenHeader()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.All(world.Handler.Requests, r => Assert.Equal(TestWorld.Token, r.Header("X-Auth-Token")));
    }

    [Fact]
    public async Task EveryRequestCarriesTheUserIdHeader()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.All(world.Handler.Requests, r => Assert.Equal(TestWorld.MyUserId, r.Header("X-User-Id")));
    }

    /// <summary>
    /// The <c>User-Agent</c> is a browser string, identical on both binaries (SPEC §5).
    /// The literal lives here rather than in the contract on purpose: a test that reads its
    /// expectation from the code under test cannot catch that code being wrong.
    /// </summary>
    [Fact]
    public async Task EveryRequestCarriesTheExactChromeUserAgent()
    {
        const string expected =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
            "Chrome/151.0.0.0 Safari/537.36";
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.All(world.Handler.Requests, r => Assert.Equal(expected, r.Header("User-Agent")));
    }

    /// <summary>No cookies: a standing session would make the user look "online" (SPEC §5).</summary>
    [Fact]
    public async Task NoRequestCarriesACookieHeader()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.All(world.Handler.Requests, r => Assert.False(r.HasHeader("Cookie")));
    }

    /// <summary>
    /// The logger writes prepared strings and headers are not logged at all, so the token
    /// cannot appear at any level (SPEC §2).
    /// </summary>
    [Fact]
    public async Task TokenNeverReachesTheLogAtAnyLevel()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.DoesNotContain(world.Log.Messages, m => m.Contains(TestWorld.Token, StringComparison.Ordinal));
    }
}
