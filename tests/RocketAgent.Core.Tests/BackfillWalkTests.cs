using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>SPEC §6, §9 — the backwards walk: where it starts, when it stops, whom it visits.</summary>
public sealed class BackfillWalkTests
{
    private const string RoomId = "room-walk";

    /// <summary>
    /// A freshly registered room has an empty <c>synced_from</c>, so the parameter is simply
    /// not passed and the server hands back the newest messages (SPEC §6).
    /// </summary>
    [Fact]
    public async Task FirstPageOfARoomWithEmptySyncedFromOmitsLatest()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full, syncedFrom: null);

        await world.Backfill.RunTickAsync();

        Assert.False(Assert.Single(world.HistoryRequests()).HasQuery("latest"));
    }

    /// <summary>
    /// There is no <c>total</c> and no next-page flag in the response — a short page is the
    /// only end-of-history signal the server gives (SPEC §6, §12.3).
    /// </summary>
    [Fact]
    public async Task PageShorterThanTheRequestedCountClosesBackfill()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full);
        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount - 1);

        await world.Backfill.RunTickAsync();

        Assert.True(world.Rooms.Get(RoomId).BackfillDone);
    }

    /// <summary>
    /// With <c>recent_depth = 200</c> and <c>count = 200</c> the border is exactly one page,
    /// and stopping is counted in walk pages, never in cache size (SPEC §6, §12.10).
    /// </summary>
    [Fact]
    public async Task RecentRoomClosesBackfillAfterOneFullPage()
    {
        var world = new TestWorld(new WatcherSettings { RecentDepth = 200 });
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Recent);
        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount);

        await world.Backfill.RunTickAsync();

        Assert.True(world.Rooms.Get(RoomId).BackfillDone);
    }

    [Fact]
    public async Task RecentRoomIsNeverAskedForASecondPage()
    {
        var world = new TestWorld(new WatcherSettings { RecentDepth = 200 });
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Recent);
        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount);

        await world.Backfill.RunTickAsync();
        await world.Backfill.RunTickAsync();

        Assert.Single(world.HistoryRequests());
    }

    [Fact]
    public async Task FullRoomStaysOpenAfterAFullPage()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full);
        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount);

        await world.Backfill.RunTickAsync();

        Assert.False(world.Rooms.Get(RoomId).BackfillDone);
    }

    [Fact]
    public async Task FullRoomClosesOnTheFirstShortPage()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full);
        world.Fake.History = (roomId, page) => page == 0
            ? ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount)
            : ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-5), 12);

        await world.Backfill.RunTickAsync();
        await world.Backfill.RunTickAsync();

        Assert.True(world.Rooms.Get(RoomId).BackfillDone);
    }

    /// <summary>
    /// <c>unset</c> and <c>none</c> have nowhere to walk and nothing to stop on; letting them
    /// into the rotation would burn the single page per tick forever (SPEC §6, §9).
    /// </summary>
    [Theory]
    [InlineData(RoomDepth.Unset)]
    [InlineData(RoomDepth.None)]
    public async Task RoomWithoutAWalkableDepthIsSkippedWhileAWalkableOneIsVisited(RoomDepth depth)
    {
        var world = new TestWorld(new WatcherSettings { BackfillPages = 1 });
        world.AddRoom(RoomId, RoomKind.Channel, depth);
        world.AddRoom("room-full", RoomKind.Channel, RoomDepth.Full);
        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount);

        await world.Backfill.RunTickAsync();

        Assert.Equal("room-full", Assert.Single(world.HistoryRequests()).Query("roomId"));
    }

    /// <summary>
    /// 50 rooms with an open backfill and <c>backfill_pages = 1</c> must produce ONE page
    /// this tick, not 50: the budget is global, rooms are visited round-robin (SPEC §6, §9).
    /// </summary>
    [Fact]
    public async Task BackfillPageBudgetIsGlobalAcrossAllRoomsAtOnce()
    {
        var world = new TestWorld(new WatcherSettings { BackfillPages = 1 });
        for (var i = 0; i < 50; i++)
        {
            world.AddRoom($"room-{i:D2}", RoomKind.Channel, RoomDepth.Full);
        }

        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount);

        await world.Backfill.RunTickAsync();

        Assert.Single(world.HistoryRequests());
    }

    [Fact]
    public async Task BackfillMovesToAnotherRoomOnTheNextTick()
    {
        var world = new TestWorld(new WatcherSettings { BackfillPages = 1 });
        for (var i = 0; i < 50; i++)
        {
            world.AddRoom($"room-{i:D2}", RoomKind.Channel, RoomDepth.Full);
        }

        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, TestWorld.Now.AddHours(-1), RocketLimits.HistoryPageCount);

        await world.Backfill.RunTickAsync();
        await world.Backfill.RunTickAsync();

        var visited = world.HistoryRequests().Select(r => r.Query("roomId")).ToArray();
        Assert.Equal(2, visited.Distinct().Count());
    }
}
