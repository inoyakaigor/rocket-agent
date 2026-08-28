using System.Net;
using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §5 — <c>429</c>, <c>5xx</c>, a network failure and a timeout skip the tick over the
/// room and touch the refusal counter not at all. The mistake this guards is expensive and
/// invisible: a burst of <c>429</c> on a noisy minute would push three live rooms out of the
/// rotation, only another <c>rooms.get</c> would bring them back, and the messages of that
/// window would already be gone.
/// </summary>
public sealed class ServiceRefusalTests
{
    private const string Failing = "room-flaky";
    private const string Healthy = "room-fine";

    private static TestWorld TwoChangedRooms()
    {
        var world = new TestWorld();

        // depth 'none' on both, so the backwards walk adds no requests of its own to the tick.
        world.AddRoom(Failing, RoomKind.Channel, RoomDepth.None);
        world.AddRoom(Healthy, RoomKind.Channel, RoomDepth.None);

        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(Failing, "c", TestWorld.Now.AddSeconds(-30), "flaky", "Шумный"),
            ServerJson.Room(Healthy, "c", TestWorld.Now.AddSeconds(-20), "fine", "Рабочий"));

        return world;
    }

    private static IEnumerable<RecordedRequest> UpdatedFor(TestWorld world, string roomId) =>
        world.SyncRequests("UPDATED").Where(r => r.Query("roomId") == roomId);

    [Fact]
    public async Task RateLimitDoesNotRaiseTheRefusalCount()
    {
        var world = new TestWorld();
        world.AddRoom(Failing);

        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(429));

        Assert.Equal(0, world.Failures.RefusalsOf(Failing));
    }

    [Fact]
    public async Task ServerErrorDoesNotRaiseTheRefusalCount()
    {
        var world = new TestWorld();
        world.AddRoom(Failing);

        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(503));

        Assert.Equal(0, world.Failures.RefusalsOf(Failing));
    }

    [Fact]
    public async Task NetworkFailureDoesNotRaiseTheRefusalCount()
    {
        var world = new TestWorld();
        world.AddRoom(Failing);

        await world.Failures.RoomFailedAsync(Failing, new HttpRequestException("connection reset by peer"));

        Assert.Equal(0, world.Failures.RefusalsOf(Failing));
    }

    [Fact]
    public async Task TimeoutDoesNotRaiseTheRefusalCount()
    {
        var world = new TestWorld();
        world.AddRoom(Failing);

        await world.Failures.RoomFailedAsync(
            Failing,
            new TaskCanceledException("the request timed out", new TimeoutException()));

        Assert.Equal(0, world.Failures.RefusalsOf(Failing));
    }

    /// <summary>Three of these in a row are still not three refusals (SPEC §5).</summary>
    [Fact]
    public async Task ThreeRateLimitsInARowLeaveTheRoomAccessible()
    {
        var world = new TestWorld();
        world.AddRoom(Failing);

        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(429));
        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(429));
        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(429));

        Assert.True(world.Rooms.Get(Failing).Accessible);
    }

    [Fact]
    public async Task ThreeServerErrorsInARowLeaveTheRoomAccessible()
    {
        var world = new TestWorld();
        world.AddRoom(Failing);

        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(500));
        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(500));
        await world.Failures.RoomFailedAsync(Failing, new RocketRequestFailed(500));

        Assert.True(world.Rooms.Get(Failing).Accessible);
    }

    /// <summary>
    /// "The tick over this room is skipped" means the other rooms still get theirs (SPEC §5).
    /// </summary>
    [Fact]
    public async Task RateLimitedRoomDoesNotStopTheTickFromReachingTheNextRoom()
    {
        var world = TwoChangedRooms();
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.TooManyRequests));

        await world.Watcher.RunAsync();

        Assert.NotEmpty(UpdatedFor(world, Healthy));
    }

    [Fact]
    public async Task ServerErrorRoomDoesNotStopTheTickFromReachingTheNextRoom()
    {
        var world = TwoChangedRooms();
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.InternalServerError));

        await world.Watcher.RunAsync();

        Assert.NotEmpty(UpdatedFor(world, Healthy));
    }

    [Fact]
    public async Task NetworkFailureDoesNotStopTheTickFromReachingTheNextRoom()
    {
        var world = TwoChangedRooms();
        world.Fake.FailRoom(Failing, FakeReply.NetworkFailure());

        await world.Watcher.RunAsync();

        Assert.NotEmpty(UpdatedFor(world, Healthy));
    }

    [Fact]
    public async Task TimeoutDoesNotStopTheTickFromReachingTheNextRoom()
    {
        var world = TwoChangedRooms();
        world.Fake.FailRoom(Failing, FakeReply.Timeout());

        await world.Watcher.RunAsync();

        Assert.NotEmpty(UpdatedFor(world, Healthy));
    }

    /// <summary>
    /// The next tick has to start from the same place, which is the whole reason no retry inside
    /// the tick exists (SPEC §5, §13).
    /// </summary>
    [Fact]
    public async Task SkippedTickLeavesTheUpdatesWatermarkWhereItWas()
    {
        var before = TestWorld.Now.AddDays(-1).ToUnixTimeMilliseconds();
        var world = TwoChangedRooms();
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.TooManyRequests));

        await world.Watcher.RunAsync();

        Assert.Equal(before, world.Rooms.Get(Failing).SyncedUpdatesMs);
    }

    [Fact]
    public async Task SkippedTickLeavesTheDeletesWatermarkWhereItWas()
    {
        var before = TestWorld.Now.AddDays(-1).ToUnixTimeMilliseconds();
        var world = TwoChangedRooms();
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.TooManyRequests));

        await world.Watcher.RunAsync();

        Assert.Equal(before, world.Rooms.Get(Failing).SyncedDeletesMs);
    }

    [Fact]
    public async Task SkippedTickDoesNotRaiseTheRefusalCount()
    {
        var world = TwoChangedRooms();
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.TooManyRequests));

        await world.Watcher.RunAsync();

        Assert.Equal(0, world.Failures.RefusalsOf(Failing));
    }

    /// <summary>
    /// A failed page of the backwards walk is not the end of history: the only end-of-history
    /// signal is a short page, and an error is not one (SPEC §6, §12.3).
    /// </summary>
    [Fact]
    public async Task FailedBackfillPageDoesNotCloseBackfillDone()
    {
        var world = new TestWorld();
        world.AddRoom(Failing, RoomKind.Channel, RoomDepth.Full);
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.InternalServerError));

        await world.Backfill.RunTickAsync();

        Assert.False(world.Rooms.Get(Failing).BackfillDone);
    }

    [Fact]
    public async Task FailedBackfillPageLeavesSyncedFromWhereItWas()
    {
        var syncedFrom = TestWorld.Now.AddDays(-30);
        var world = new TestWorld();
        world.AddRoom(Failing, RoomKind.Channel, RoomDepth.Full, syncedFrom: syncedFrom);
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.InternalServerError));

        await world.Backfill.RunTickAsync();

        Assert.Equal(syncedFrom, world.Rooms.Get(Failing).SyncedFrom);
    }

    /// <summary>
    /// And nothing of the failed page reaches the cache — a half-written page would put a hole
    /// inside a boundary that promises there is none (SPEC §6).
    /// </summary>
    [Fact]
    public async Task FailedBackfillPageWritesNoMessages()
    {
        var world = new TestWorld();
        world.AddRoom(Failing, RoomKind.Channel, RoomDepth.Full);
        world.Fake.FailRoom(Failing, FakeReply.Error(HttpStatusCode.InternalServerError));

        await world.Backfill.RunTickAsync();

        Assert.Empty(world.Messages.ForRoom(Failing));
    }
}
