using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4, §5, §9 — losing access to a room. The flag is about losing access, not lacking it:
/// a room we were never in does not appear in the table at all, but one we were thrown out of
/// would otherwise produce one guaranteed-wrong request every minute forever.
/// </summary>
public sealed class AccessRefusalTests
{
    private const string RoomId = "room-lost";

    private static RocketRequestFailed NotAllowed() => new(400, RocketFailure.NotAllowed);

    private static RocketRequestFailed Forbidden() => new(403);

    private static RocketRequestFailed RoomNotFound() => new(400, RocketFailure.RoomNotFound);

    /// <summary>
    /// docs/bugs/42: the room the server says it has never heard of. Three ticks of that and it
    /// leaves the rotation, instead of costing a guaranteed-wrong request a minute forever.
    /// </summary>
    [Fact]
    public async Task ThirdRoomNotFoundInARowClearsTheAccessibleFlag()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, RoomNotFound());
        await world.Failures.RoomFailedAsync(RoomId, RoomNotFound());
        await world.Failures.RoomFailedAsync(RoomId, RoomNotFound());

        Assert.False(world.Rooms.Get(RoomId).Accessible);
    }

    /// <summary>
    /// docs/bugs/42: and the line about it says which room that was. An identifier alone sends
    /// the reader to the database to find out what he is looking at (SPEC §4, §12.18).
    /// </summary>
    [Fact]
    public async Task FailureLineNamesTheRoom()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, fname: "FT-1_MainUpdates");

        await world.Failures.RoomFailedAsync(RoomId, RoomNotFound());

        Assert.Contains(
            world.Log.Messages,
            m => m.Contains($"room {RoomId} (FT-1_MainUpdates) tick failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LineAboutLosingAccessNamesTheRoom()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, fname: "FT-1_MainUpdates");

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.Contains(
            world.Log.Messages,
            m => m.Contains($"room {RoomId} (FT-1_MainUpdates) marked inaccessible", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NotAllowedRaisesTheRoomsRefusalCount()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, NotAllowed());

        Assert.Equal(1, world.Failures.RefusalsOf(RoomId));
    }

    [Fact]
    public async Task ForbiddenRaisesTheRoomsRefusalCount()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.Equal(1, world.Failures.RefusalsOf(RoomId));
    }

    [Fact]
    public async Task RefusalCountsOnlyForTheRoomThatWasRefused()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        world.AddRoom("room-fine");

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.Equal(0, world.Failures.RefusalsOf("room-fine"));
    }

    [Fact]
    public async Task FirstRefusalLeavesTheRoomAccessible()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.True(world.Rooms.Get(RoomId).Accessible);
    }

    [Fact]
    public async Task SecondRefusalLeavesTheRoomAccessible()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.True(world.Rooms.Get(RoomId).Accessible);
    }

    /// <summary>SPEC §4, §9: the third refusal in a row clears the flag.</summary>
    [Fact]
    public async Task ThirdConsecutiveRefusalClearsTheAccessibleFlag()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.False(world.Rooms.Get(RoomId).Accessible);
    }

    /// <summary>Only consecutive refusals count — a successful answer ends the run (SPEC §5).</summary>
    [Fact]
    public async Task SuccessResetsTheRefusalCount()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        world.Failures.RoomSucceeded(RoomId);

        Assert.Equal(0, world.Failures.RefusalsOf(RoomId));
    }

    /// <summary>
    /// Two refusals, a success, another refusal — that is one refusal in a row, not three, and
    /// the room stays in the rotation (SPEC §5).
    /// </summary>
    [Fact]
    public async Task RefusalAfterASuccessDoesNotClearTheAccessibleFlag()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        world.Failures.RoomSucceeded(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.True(world.Rooms.Get(RoomId).Accessible);
    }

    [Fact]
    public async Task RefusalCountIsCountedAgainFromOneAfterASuccess()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        world.Failures.RoomSucceeded(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.Equal(1, world.Failures.RefusalsOf(RoomId));
    }

    /// <summary>
    /// The point of the flag: the room drops out of the walk, so it stops costing a request
    /// (SPEC §9).
    /// </summary>
    [Fact]
    public async Task RoomThatLostAccessGetsNoBackfillPage()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full, accessible: false);

        await world.Backfill.RunTickAsync();

        Assert.Empty(world.HistoryRequests());
    }

    /// <summary>
    /// And its cache stays readable — dropping out of the rotation is not forgetting the room
    /// (SPEC §4).
    /// </summary>
    [Fact]
    public async Task RoomThatLostAccessStaysInTheTable()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());
        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.NotNull(world.Rooms.Find(RoomId));
    }

    /// <summary>
    /// The flag returns to one only for a room that first disappeared from <c>rooms.get</c> and
    /// then showed up again. Plain presence does not restore it: in the rare loss of access
    /// membership stays and only the read right is gone, so such a room keeps arriving in
    /// <c>update[]</c> every tick, and "present =&gt; accessible = 1" would loop forever
    /// (SPEC §4).
    /// </summary>
    [Fact]
    public async Task RoomThatDisappearedAndCameBackGetsTheAccessibleFlagBack()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, accessible: false);
        var present = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "c", TestWorld.Now.AddSeconds(-30), "chan", "Канал"));

        world.Fake.RoomsGet = present;
        await world.Watcher.RunAsync();
        Assert.False(world.Rooms.Get(RoomId).Accessible);

        world.Fake.RoomsGet = ServerJson.RoomsGet([], [ServerJson.Removed(RoomId)]);
        await world.Watcher.RunAsync();
        world.Fake.RoomsGet = present;
        await world.Watcher.RunAsync();

        Assert.True(world.Rooms.Get(RoomId).Accessible);
    }

    /// <summary>
    /// A room that came back is polled in the same tick — otherwise it would stay silent for one
    /// more minute for no reason. And until it has been gone, being in the answer buys it no
    /// request at all (SPEC §4, §9).
    /// </summary>
    [Fact]
    public async Task RoomThatDisappearedAndCameBackIsPolledInTheSameTick()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, accessible: false);
        var present = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "c", TestWorld.Now.AddSeconds(-30), "chan", "Канал"));

        world.Fake.RoomsGet = present;
        await world.Watcher.RunAsync();
        Assert.Empty(world.SyncRequests("UPDATED"));

        world.Fake.RoomsGet = ServerJson.RoomsGet([], [ServerJson.Removed(RoomId)]);
        await world.Watcher.RunAsync();
        world.Fake.RoomsGet = present;
        await world.Watcher.RunAsync();

        Assert.NotEmpty(world.SyncRequests("UPDATED"));
    }

    /// <summary>
    /// A refusal is not a reason to move a watermark: the next tick has to start from the same
    /// place (SPEC §5, §6).
    /// </summary>
    [Fact]
    public async Task RefusalLeavesTheUpdatesWatermarkWhereItWas()
    {
        const long watermark = 1_755_274_092_933;
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, syncedUpdatesMs: watermark);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.Equal(watermark, world.Rooms.Get(RoomId).SyncedUpdatesMs);
    }

    [Fact]
    public async Task RefusalLeavesTheDeletesWatermarkWhereItWas()
    {
        const long watermark = 1_755_100_000_111;
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, syncedDeletesMs: watermark);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.Equal(watermark, world.Rooms.Get(RoomId).SyncedDeletesMs);
    }

    /// <summary>SPEC §6: the coverage boundary is not something an error may move.</summary>
    [Fact]
    public async Task RefusalLeavesSyncedFromWhereItWas()
    {
        var syncedFrom = TestWorld.Now.AddDays(-30);
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full, syncedFrom: syncedFrom);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.Equal(syncedFrom, world.Rooms.Get(RoomId).SyncedFrom);
    }

    [Fact]
    public async Task RefusalDoesNotCloseBackfillDone()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full);

        await world.Failures.RoomFailedAsync(RoomId, Forbidden());

        Assert.False(world.Rooms.Get(RoomId).BackfillDone);
    }
}
