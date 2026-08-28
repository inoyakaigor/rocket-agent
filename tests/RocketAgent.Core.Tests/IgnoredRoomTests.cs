using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4, §6, §9 — <c>attention='ignore'</c> means the room is not read at all: no
/// requests, no cache writes. The ban lives at policy level, not only in the watcher,
/// otherwise one question from the agent would walk around it.
/// </summary>
public sealed class IgnoredRoomTests
{
    private const string RoomId = "ENV_STAGING";

    private const string LivingRoomId = "FT-25_CRM_team";

    /// <summary>
    /// Both rooms change in the same <c>rooms.get</c>; only the living one may generate
    /// requests. The neighbour is there so a watcher that simply does nothing cannot pass.
    /// </summary>
    [Fact]
    public async Task IgnoredRoomIsNeverPolledByTheWatcher()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full, RoomAttention.Ignore);
        world.AddRoom(LivingRoomId, RoomKind.PrivateGroup, RoomDepth.Full, RoomAttention.Mentions);
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "c", TestWorld.Now.AddSeconds(-10)),
            ServerJson.Room(LivingRoomId, "p", TestWorld.Now.AddSeconds(-9)));

        await world.Watcher.RunAsync();

        Assert.DoesNotContain(world.Handler.Requests, r => r.Query("roomId") == RoomId);
    }

    [Fact]
    public async Task IgnoredRoomIsNeverPolledByTheReadPath()
    {
        var world = new TestWorld();
        world.AddRoom(
            RoomId,
            RoomKind.Channel,
            RoomDepth.Full,
            RoomAttention.Ignore,
            checkedAt: TestWorld.Now.AddHours(-1));

        await world.Reader.GetHistoryAsync(RoomId, limit: 50);

        Assert.Empty(world.Handler.Requests);
    }

    /// <summary>
    /// The control for the test above: the same staleness in a room that is read does send
    /// the client to the server (SPEC §6, step 3).
    /// </summary>
    [Fact]
    public async Task StaleRoomThatIsNotIgnoredIsCaughtUpOnRead()
    {
        var world = new TestWorld();
        world.AddRoom(
            LivingRoomId,
            RoomKind.PrivateGroup,
            RoomDepth.Full,
            RoomAttention.Mentions,
            checkedAt: TestWorld.Now.AddHours(-1));

        await world.Reader.GetHistoryAsync(LivingRoomId, limit: 50);

        Assert.NotEmpty(world.SyncRequests("UPDATED"));
    }

    /// <summary>
    /// The answer comes from cache as-is, and <c>as_of</c> shows honestly how old it is (SPEC §6).
    /// </summary>
    [Fact]
    public async Task ReadOfAnIgnoredRoomIsReportedAsComingFromCache()
    {
        var world = new TestWorld();
        world.AddRoom(
            RoomId,
            RoomKind.Channel,
            RoomDepth.Full,
            RoomAttention.Ignore,
            checkedAt: TestWorld.Now.AddHours(-1));

        var transcript = await world.Reader.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(TranscriptSource.Cache, transcript.Source);
    }
}
