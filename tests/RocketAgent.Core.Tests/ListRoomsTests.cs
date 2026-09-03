using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — <c>list_rooms</c>, the operation triage stands on: name, kind, depth, attention,
/// the bounds of guaranteed coverage and the number of messages <b>in cache</b>. It runs before
/// the download and by names alone (SPEC §11, <c>SPEC-triage.md</c>), so it reads no message
/// bodies and asks the server for nothing.
/// </summary>
public sealed class ListRoomsTests
{
    private const string RoomId = "room-crm-frontend";

    private const string OtherRoomId = "room-env-staging";

    /// <summary>
    /// Navigation over a cache that hides rooms is navigation over half the picture: every room
    /// the watcher has seen is a line.
    /// </summary>
    [Fact]
    public void ListRoomsReturnsEveryRoomTheCacheKnows()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        world.AddRoom(OtherRoomId);

        Assert.Equal(
            new[] { RoomId, OtherRoomId },
            world.Operations.ListRooms().Select(room => room.RoomId).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The display name and not the slug (SPEC §4, §12.18): triage is done by a human reading
    /// the names, and <c>rsFvkNbHZwKALX4xK</c> names nothing to them.
    /// </summary>
    [Fact]
    public void ListRoomsCarriesTheDisplayNameAndNotTheSlug()
    {
        var world = new TestWorld();
        world.Rooms.Save(CacheRows.Room(RoomId));

        Assert.Equal("CRM-Frontend", Single(world).Fname);
    }

    /// <summary>
    /// Kind is one of the three fields triage sorts by, and it comes off <c>rooms.get</c>
    /// without reading a single message (SPEC §11).
    /// </summary>
    [Fact]
    public void ListRoomsCarriesTheKindOfTheRoom()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, kind: RoomKind.Direct);

        Assert.Equal(RoomKind.Direct, Single(world).Kind);
    }

    /// <summary>
    /// Depth and attention are what triage is about: the agent reads the marks that are already
    /// set to see what is still <c>unset</c> (SPEC §11).
    /// </summary>
    [Fact]
    public void ListRoomsCarriesTheDepthAndAttentionMarksOfTheRoom()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, depth: RoomDepth.Recent, attention: RoomAttention.Digest);

        var room = Single(world);

        Assert.Equal((RoomDepth.Recent, RoomAttention.Digest), (room.Depth, room.Attention));
    }

    /// <summary>
    /// The lower bound of guaranteed coverage is <c>synced_from</c> and never <c>MIN(ts)</c>
    /// (SPEC §4, §6): the oldest cached message says nothing about what was never downloaded.
    /// </summary>
    [Fact]
    public void ListRoomsReportsCoverageFromAsTheSyncedFromOfTheRoom()
    {
        var world = new TestWorld();
        var syncedFrom = TestWorld.Now.AddDays(-90);
        world.AddRoom(RoomId, syncedFrom: syncedFrom);
        world.Messages.Upsert(CacheRows.Message("msg-older", roomId: RoomId, ts: TestWorld.Now.AddDays(-120)));

        Assert.Equal(syncedFrom, Single(world).CoverageFrom);
    }

    /// <summary>
    /// The upper bound is the room's <c>MAX(ts)</c>, which is why SPEC §4 gives the table no
    /// <c>synced_to</c> column at all.
    /// </summary>
    [Fact]
    public void ListRoomsReportsCoverageToAsTheNewestCachedMessage()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, syncedFrom: TestWorld.Now.AddDays(-90));
        world.Messages.Upsert(CacheRows.Message("msg-first", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-9)));
        world.Messages.Upsert(CacheRows.Message("msg-last", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-2)));

        Assert.Equal(TestWorld.Now.AddMinutes(-2), Single(world).CoverageTo);
    }

    /// <summary>
    /// The count is the messages of that room in the cache (SPEC §11) — not the room's traffic
    /// on the server, and not the neighbour's rows either.
    /// </summary>
    [Fact]
    public void ListRoomsCountsTheCachedMessagesOfItsOwnRoomOnly()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        world.AddRoom(OtherRoomId);
        world.Messages.Upsert(CacheRows.Message("msg-mine-one", roomId: RoomId));
        world.Messages.Upsert(CacheRows.Message("msg-mine-two", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-1)));
        world.Messages.Upsert(CacheRows.Message("msg-theirs", roomId: OtherRoomId));

        Assert.Equal(
            2,
            world.Operations.ListRooms().Single(room => room.RoomId == RoomId).CachedMessages);
    }

    /// <summary>
    /// Triage comes before the download (SPEC §11): a <c>list_rooms</c> that touched the server
    /// would start pulling in the history of exactly the rooms the user has not agreed to read.
    /// </summary>
    [Fact]
    public void ListRoomsAsksTheServerForNothing()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddDays(-3));

        world.Operations.ListRooms();

        Assert.Empty(world.Handler.Requests);
    }

    private static RoomListEntry Single(TestWorld world) => world.Operations.ListRooms().Single();

    /// <summary>
    /// SPEC §11, §12.10: the count is asked of the store as a count. Going through
    /// <c>ForRoom</c> materialises every row, and <c>list_rooms</c> asks for every room — on the
    /// measured volume that is 600 thousand messages pulled into memory per call, and the skill
    /// that triages rooms calls it.
    /// </summary>
    [Fact]
    public void CountingCachedMessagesDoesNotMaterialiseThem()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        world.AddRoom(OtherRoomId);

        world.Operations.ListRooms();

        Assert.Equal(0, world.Messages.ForRoomCalls);
    }
}
