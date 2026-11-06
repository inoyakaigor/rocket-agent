using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §5, §6 — a room the cache has never heard of is asked about, not refused
/// (docs/bugs/13).
///
/// <c>rooms.get</c> was marked watcher-only, and the consequence was concrete: a room the watcher
/// had never seen could not be opened from Claude Desktop at all. Not because the user lacks
/// access — because our own table had no row for it. In the user's model the database is a cache,
/// and a cache miss costs one more request rather than making the question unanswerable.
/// </summary>
public sealed class UnknownRoomTests
{
    private const string RoomId = "room-nobody-saw";

    [Fact]
    public async Task ARoomTheCacheNeverSawIsOpenedFromTheServer()
    {
        var world = Listing();

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(RoomId, transcript.RoomId);
    }

    /// <summary>And it is written down, so the next question does not ask again.</summary>
    [Fact]
    public async Task TheRoomIsRegisteredOnTheWayThrough()
    {
        var world = Listing();

        await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.NotNull(world.Rooms.Find(RoomId));
    }

    /// <summary>
    /// By name as well as by id. The name is the only handle a person has — «дай историю SEO» —
    /// and a room stored under its id alone would stay unfindable by it.
    /// </summary>
    [Fact]
    public async Task ARoomTheCacheNeverSawIsFoundByItsName()
    {
        var world = Listing();

        var transcript = await world.Operations.GetHistoryAsync("seo", limit: 50);

        Assert.Equal(RoomId, transcript.RoomId);
    }

    /// <summary>
    /// A room the server does not list either is still a refusal. That is a room the user has no
    /// access to, and an empty transcript would read as "nobody wrote there" (SPEC §11).
    /// </summary>
    [Fact]
    public async Task ARoomTheServerDoesNotListIsStillRefused()
    {
        var world = Listing();

        await Assert.ThrowsAsync<UnknownRoomException>(
            () => world.Operations.GetHistoryAsync("room-not-mine", limit: 50));
    }

    /// <summary>
    /// A room already in the cache costs no <c>rooms.get</c> at all. The discovery is the miss
    /// path, and putting a full room listing behind every read would undo the cache.
    /// </summary>
    [Fact]
    public async Task AKnownRoomIsNotLookedUpOnTheServer()
    {
        var world = Listing();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now);

        await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Empty(world.Handler.Requests.Where(request => request.Path.Contains("rooms.get")));
    }

    /// <summary>
    /// A room with an unknown <c>t</c> is not written even when the server lists it: its history
    /// endpoint cannot be guessed, so the row would be one nothing can be read from (SPEC §9).
    /// </summary>
    [Fact]
    public async Task ARoomWithAnUnknownKindIsNotRegistered()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room("room-omnichannel", "l", TestWorld.Now));

        await Assert.ThrowsAsync<UnknownRoomException>(
            () => world.Operations.GetHistoryAsync("room-omnichannel", limit: 50));

        Assert.Null(world.Rooms.Find("room-omnichannel"));
    }

    /// <summary>
    /// And it is read although nobody has marked it up (docs/bugs/43). <c>depth</c> is the
    /// watcher's policy for how much of the history to download in the background; the read path
    /// does not consult it, and only <c>attention=ignore</c> stops a read. The live session
    /// believed the opposite and asked a human to run <c>set-room</c> and wait for the watcher,
    /// to read a thread one <c>get_history</c> away.
    /// </summary>
    [Fact]
    public async Task ARoomNobodyHasMarkedUpIsStillRead()
    {
        var world = Listing();

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(RoomDepth.Unset, world.Rooms.Get(RoomId).Depth);
        Assert.Equal(RoomId, transcript.RoomId);
    }

    /// <summary>A server listing this one room, under a name a person would type.</summary>
    private static TestWorld Listing()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "p", TestWorld.Now, name: "seo", fname: "SEO"));

        return world;
    }
}
