using System.Net;
using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §5 — on <c>429</c> the client waits until <c>Retry-After</c>, and until the moment in
/// <c>X-Ratelimit-Reset</c> when there is no <c>Retry-After</c>. The clock and the pause are
/// both injected, because a test that really slept would be a test nobody runs.
/// </summary>
public sealed class RateLimitPauseTests
{
    private const string RoomId = "room-throttled";

    [Fact]
    public async Task RateLimitPausesForTheRetryAfterTheServerSent()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        var failure = new RocketRequestFailed(429, retryAfter: TimeSpan.FromSeconds(30));

        await world.Failures.RoomFailedAsync(RoomId, failure);

        Assert.Equal(TimeSpan.FromSeconds(30), Assert.Single(world.Delay.Pauses));
    }

    /// <summary>
    /// Without <c>Retry-After</c> the wait comes from <c>X-Ratelimit-Reset</c>, which is an
    /// instant in milliseconds — so the pause is that instant minus now (SPEC §5, §12.17).
    /// </summary>
    [Fact]
    public async Task RateLimitWithoutRetryAfterPausesUntilTheRateLimitReset()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        var failure = new RocketRequestFailed(429, rateLimitReset: TestWorld.Now.AddSeconds(45));

        await world.Failures.RoomFailedAsync(RoomId, failure);

        Assert.Equal(TimeSpan.FromSeconds(45), Assert.Single(world.Delay.Pauses));
    }

    /// <summary>SPEC §5 states the order outright: <c>Retry-After</c> first, the reset only otherwise.</summary>
    [Fact]
    public async Task RetryAfterIsPreferredOverTheRateLimitReset()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        var failure = new RocketRequestFailed(
            429,
            retryAfter: TimeSpan.FromSeconds(30),
            rateLimitReset: TestWorld.Now.AddSeconds(45));

        await world.Failures.RoomFailedAsync(RoomId, failure);

        Assert.Equal(TimeSpan.FromSeconds(30), Assert.Single(world.Delay.Pauses));
    }

    /// <summary>The pause belongs to <c>429</c> alone; <c>5xx</c> just skips the tick (SPEC §5).</summary>
    [Fact]
    public async Task ServerErrorCausesNoPause()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, new RocketRequestFailed(503));

        Assert.Empty(world.Delay.Pauses);
    }

    [Fact]
    public async Task AccessRefusalCausesNoPause()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, new RocketRequestFailed(403));

        Assert.Empty(world.Delay.Pauses);
    }

    [Fact]
    public async Task NetworkFailureCausesNoPause()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, new HttpRequestException("connection reset by peer"));

        Assert.Empty(world.Delay.Pauses);
    }

    /// <summary>
    /// The whole path end to end: the header the server sent becomes the pause the client took
    /// (SPEC §5).
    /// </summary>
    [Fact]
    public async Task RateLimitHeaderFromTheServerBecomesThePauseTheClientTakes()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.None);
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "c", TestWorld.Now.AddSeconds(-30), "chan", "Канал"));
        world.Fake.FailRoom(
            RoomId,
            FakeReply.Error(HttpStatusCode.TooManyRequests, headers: [("Retry-After", "17")]));

        await world.Watcher.RunAsync();

        Assert.Contains(TimeSpan.FromSeconds(17), world.Delay.Pauses);
    }
}
