using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §6, §11 — the age of the data is always visible. Every operation that reads messages
/// carries <c>as_of</c>, <c>source</c> and the bounds of guaranteed coverage
/// <c>[synced_from, MAX(ts)]</c>, and freshness is reported per room and never per answer:
/// a search walking many rooms has no single <c>as_of</c>, and pretending it has one lies about
/// the stalest of them.
/// </summary>
public sealed class ReadHonestyTests
{
    private const string RoomId = "room-crm-frontend";

    [Fact]
    public async Task AnswerFromTheCacheSaysItCameFromTheCache()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(TranscriptSource.Cache, transcript.Source);
    }

    [Fact]
    public async Task AnswerAfterACatchUpSaysItCameFromTheServer()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddHours(-1));

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(TranscriptSource.Server, transcript.Source);
    }

    /// <summary><c>as_of</c> is when this room was last checked against the server (SPEC §6).</summary>
    [Fact]
    public async Task AnswerCarriesTheMomentTheRoomWasLastCheckedAgainstTheServer()
    {
        var checkedAt = TestWorld.Now.AddSeconds(-2);
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: checkedAt);

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(checkedAt, transcript.AsOf);
    }

    /// <summary>
    /// The lower bound is <c>synced_from</c> — the walk cursor, never <c>MIN(ts)</c>, which
    /// would widen the promise onto a range nobody read (SPEC §4, §6).
    /// </summary>
    [Fact]
    public async Task AnswerCarriesSyncedFromAsTheLowerBoundOfCoverage()
    {
        var syncedFrom = TestWorld.Now.AddDays(-30);
        var world = new TestWorld();
        world.AddRoom(RoomId, syncedFrom: syncedFrom, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("m-older", roomId: RoomId, ts: TestWorld.Now.AddDays(-400)));

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(syncedFrom, transcript.CoverageFrom);
    }

    [Fact]
    public async Task AnswerCarriesTheNewestCachedTsAsTheUpperBoundOfCoverage()
    {
        var newest = TestWorld.Now.AddMinutes(-5);
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("m-old", roomId: RoomId, ts: newest.AddDays(-1)));
        world.Messages.Upsert(CacheRows.Message("m-new", roomId: RoomId, ts: newest));

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Equal(newest, transcript.CoverageTo);
    }

    /// <summary>
    /// Three rooms of different staleness give three values of <c>as_of</c> — one per room. A
    /// single value for such an answer does not exist (SPEC §11).
    /// </summary>
    [Fact]
    public async Task SearchAcrossThreeRoomsReportsFreshnessOncePerRoom()
    {
        var world = SearchWorldOfThreeRooms();

        var result = await world.Operations.SearchMessagesAsync("отчёт", roomId: null, limit: 50);

        Assert.Equal(3, result.Rooms.Count);
    }

    [Fact]
    public async Task EachSearchedRoomCarriesItsOwnAsOfAndNotASharedOne()
    {
        var world = SearchWorldOfThreeRooms();

        var result = await world.Operations.SearchMessagesAsync("отчёт", roomId: null, limit: 50);

        Assert.Equal(
            world.Rooms.All().ToDictionary(r => r.Id, r => r.CheckedAt),
            result.Rooms.ToDictionary(r => r.RoomId, r => r.AsOf));
    }

    /// <summary>Three rooms, one hit each, each checked at a different moment.</summary>
    private static TestWorld SearchWorldOfThreeRooms()
    {
        var world = new TestWorld();

        for (var i = 1; i <= 3; i++)
        {
            var roomId = $"room-{i}";
            world.AddRoom(roomId, checkedAt: TestWorld.Now.AddMinutes(-i));
            world.Messages.Upsert(CacheRows.Message($"m-{i}", roomId: roomId, text: "Отчёт за июль"));
        }

        return world;
    }
}
