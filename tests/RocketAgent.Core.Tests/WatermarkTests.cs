using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>SPEC §4, §6 — the two millisecond watermarks and the coverage boundary.</summary>
public sealed class WatermarkTests
{
    private const string RoomId = "room-fresh";

    /// <summary>
    /// Zero would send the chain off to dig the room out from the beginning of time; the
    /// volume of the download must be set by the depth policy, not by where the delta
    /// happened to start (SPEC §6).
    /// </summary>
    [Fact]
    public void NewRoomStartsItsUpdatesWatermarkAtNow()
    {
        var world = new TestWorld();
        var info = new RoomInfo
        {
            Id = RoomId,
            Kind = "c",
            Name = "chan",
            Fname = "Канал",
            UpdatedAt = TestWorld.Now.AddMinutes(-1),
        };

        world.Tail.RegisterRoom(info);

        Assert.Equal(TestWorld.Now.ToUnixTimeMilliseconds(), world.Rooms.Get(RoomId).SyncedUpdatesMs);
    }

    [Fact]
    public void NewRoomStartsItsDeletesWatermarkAtNow()
    {
        var world = new TestWorld();
        var info = new RoomInfo
        {
            Id = RoomId,
            Kind = "c",
            Name = "chan",
            Fname = "Канал",
            UpdatedAt = TestWorld.Now.AddMinutes(-1),
        };

        world.Tail.RegisterRoom(info);

        Assert.Equal(TestWorld.Now.ToUnixTimeMilliseconds(), world.Rooms.Get(RoomId).SyncedDeletesMs);
    }

    /// <summary>
    /// The watermark follows <c>max(_updatedAt)</c> of what arrived — not the last element
    /// of the page. The fixture puts the maximum in the middle so the difference shows.
    /// </summary>
    [Fact]
    public async Task UpdatesWatermarkMovesToMaxUpdatedAtOfThePage()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel);
        var newest = TestWorld.Now.AddMinutes(-1);

        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            ServerJson.Message("m1", RoomId, TestWorld.Now.AddMinutes(-10), TestWorld.Now.AddMinutes(-10)),
            ServerJson.Message("m2", RoomId, TestWorld.Now.AddMinutes(-9), newest),
            ServerJson.Message("m3", RoomId, TestWorld.Now.AddMinutes(-8), TestWorld.Now.AddMinutes(-5)),
        ]);

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.Equal(newest.ToUnixTimeMilliseconds(), world.Rooms.Get(RoomId).SyncedUpdatesMs);
    }

    /// <summary>
    /// An empty DELETED chain means "nothing deleted up to now", which is true, and the
    /// watermark doubles as the mark of the last check (SPEC §6).
    /// </summary>
    [Fact]
    public async Task EmptyDeletesChainMovesItsWatermarkToNow()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel);
        world.Fake.Deleted = ServerJson.SyncPage();

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.Equal(TestWorld.Now.ToUnixTimeMilliseconds(), world.Rooms.Get(RoomId).SyncedDeletesMs);
    }

    /// <summary>An empty history page moves no coverage boundary (SPEC §6).</summary>
    [Fact]
    public async Task EmptyHistoryPageLeavesSyncedFromWhereItWas()
    {
        var syncedFrom = new DateTimeOffset(2026, 5, 18, 7, 16, 54, 321, TimeSpan.Zero);
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full, syncedFrom: syncedFrom);
        world.Fake.History = (_, _) => ServerJson.HistoryPage();

        await world.Backfill.RunTickAsync();

        Assert.Equal(syncedFrom, world.Rooms.Get(RoomId).SyncedFrom);
    }

    /// <summary>
    /// A year-old edit in a <c>recent</c> room arrives through the delta. The row is
    /// written; the coverage boundary stays an honest "everything is here" guarantee (SPEC §6).
    /// </summary>
    [Fact]
    public async Task DeltaMessageOlderThanCoverageIsStillWrittenToCache()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Recent, syncedFrom: TestWorld.Now.AddDays(-30));
        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            ServerJson.Message("m-ancient", RoomId, TestWorld.Now.AddDays(-400), TestWorld.Now.AddMinutes(-1)),
        ]);

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.NotNull(world.Messages.Find("m-ancient"));
    }

    [Fact]
    public async Task DeltaMessageOlderThanCoverageDoesNotMoveSyncedFrom()
    {
        var coverageFrom = TestWorld.Now.AddDays(-30);
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Recent, syncedFrom: coverageFrom);
        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            ServerJson.Message("m-ancient", RoomId, TestWorld.Now.AddDays(-400), TestWorld.Now.AddMinutes(-1)),
        ]);

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.Equal(coverageFrom, world.Rooms.Get(RoomId).SyncedFrom);
    }

    /// <summary>
    /// The <c>latest</c> boundary is exclusive, so the cursor stores the <c>ts</c> of the
    /// last message actually written — not one tick before or after it (SPEC §5, §6).
    /// </summary>
    [Fact]
    public async Task SyncedFromKeepsTheExactTsOfTheLastWrittenMessage()
    {
        var newest = TestWorld.Now.AddHours(-1);
        var oldestOnPage = newest.AddMinutes(-(RocketLimits.HistoryPageCount - 1));
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, RoomDepth.Full);
        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(roomId, newest, RocketLimits.HistoryPageCount);

        await world.Backfill.RunTickAsync();

        Assert.Equal(oldestOnPage, world.Rooms.Get(RoomId).SyncedFrom);
    }
}
