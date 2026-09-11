using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §6, §11 — reading a period, as an agent actually asks for one.
///
/// All three of these came out of one live session: the user asked an agent in Claude Desktop
/// what had been written in a chat today, with the watcher not running. The agent found the room
/// by name, was refused, retried with the id, and got a successful answer holding no messages at
/// all — while the messages sat on the server. Nothing in that answer said so.
/// </summary>
public sealed class RangeReadTests
{
    private const string RoomId = "room-crm-frontend";

    private static readonly DateTimeOffset DayStart = new(2026, 8, 15, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A range that reaches past what the cache holds catches the tail up first.
    ///
    /// The old rule answered every closed range out of the cache, on the reasoning that a range
    /// which ended days ago cannot gain anything from the tail. True — but "today" is a closed
    /// range too, and its upper bound is now. With the watcher off, asking for today returned an
    /// empty transcript, which reads as "nobody wrote", and the whole point of the read path of
    /// §6 is that the reader catches up for itself.
    /// </summary>
    [Fact]
    public async Task ARangeReachingPastTheCacheCatchesTheTailUp()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddHours(-2));
        world.Fake.Updated = ServerJson.SyncPage(
            updated: [ServerJson.Message("msg-new", RoomId, TestWorld.Now.AddMinutes(-5))]);

        var transcript = await world.Operations.GetRangeAsync(
            RoomId,
            TestWorld.Now.AddDays(-1),
            TestWorld.Now,
            limit: 50);

        Assert.Single(transcript.Messages, message => message.Id == "msg-new");
        Assert.Equal(TranscriptSource.Server, transcript.Source);
    }

    /// <summary>
    /// And a range wholly inside what the cache covers still asks the server for nothing. This
    /// is the half of the old rule that was right, and losing it would put a request behind
    /// every question about last week.
    ///
    /// "Inside" now means inside at both ends, and this test had to say so (docs/bugs/13). The
    /// upper bound has to be older than the newest cached message — a range ending at midnight
    /// tonight is not inside the cache, and the first version of this test asked for one and was
    /// right to fail. The lower bound has to be no older than <c>synced_from</c>, because that
    /// is where guaranteed coverage begins: below it the cache holding nothing and the client
    /// never having downloaded anything look identical, and the reader now digs rather than
    /// answering "nobody wrote there".
    /// </summary>
    [Fact]
    public async Task ARangeInsideTheCacheAsksTheServerForNothing()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddHours(-2), syncedFrom: DayStart.AddHours(-1));
        await world.CacheAsync(ServerJson.Message("msg-old", RoomId, DayStart.AddHours(9)));
        await world.CacheAsync(ServerJson.Message("msg-late", RoomId, TestWorld.Now.AddMinutes(-1)));

        var before = world.Handler.Requests.Count;
        var transcript = await world.Operations.GetRangeAsync(
            RoomId,
            DayStart,
            DayStart.AddHours(12),
            limit: 50);

        Assert.Equal(before, world.Handler.Requests.Count);
        Assert.Equal(TranscriptSource.Cache, transcript.Source);
        Assert.Single(transcript.Messages, message => message.Id == "msg-old");
    }

    /// <summary>
    /// A room named the way the human sees it is found. The agent had the name from list_rooms,
    /// passed it, and was told the room is unknown — which reads as "no such chat" rather than
    /// "wrong identifier". SPEC §4 says a room answers to both its names, and reading is not a
    /// place that rule stops applying.
    /// </summary>
    [Fact]
    public async Task AReadFindsTheRoomByTheNameTheHumanSees()
    {
        var world = new TestWorld();
        var room = world.AddRoom(RoomId, checkedAt: TestWorld.Now);
        world.Rooms.Save(room with { Name = "r.dementev", Fname = "Dementev Roman" });

        var byName = await world.Operations.GetHistoryAsync("r.dementev", limit: 5);
        var byFname = await world.Operations.GetHistoryAsync("Dementev Roman", limit: 5);

        Assert.Equal(RoomId, byName.RoomId);
        Assert.Equal(RoomId, byFname.RoomId);
    }

    /// <summary>A name nobody answers to is still a refusal, and still names what was asked for.</summary>
    [Fact]
    public async Task AnUnknownNameIsStillRefused() =>
        await Assert.ThrowsAsync<UnknownRoomException>(
            () => new TestWorld().Operations.GetHistoryAsync("no-such-room", limit: 5));
}
