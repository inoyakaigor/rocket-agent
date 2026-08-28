using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — <c>get_history(room, limit, from, to)</c> reads a range, and a range lives in the
/// cache: the tail is the only thing the server is ever asked for (SPEC §6). The bounds of
/// coverage travel with such an answer without exception, otherwise "nobody wrote in that
/// range" is indistinguishable from "we never downloaded it".
/// </summary>
public sealed class RangeReadTests
{
    private const string RoomId = "room-crm-frontend";

    private static readonly DateTimeOffset From = TestWorld.Now.AddDays(-10);

    private static readonly DateTimeOffset To = TestWorld.Now.AddDays(-5);

    /// <summary>
    /// The room is stale on purpose: even then a range read stays inside the cache, because
    /// catching up the tail could not add anything to a window that closed days ago.
    /// </summary>
    [Fact]
    public async Task RangeReadOfAStaleRoomStillMakesNoRequests()
    {
        var world = RoomWithMessagesAroundTheRange();

        await world.Operations.GetRangeAsync(RoomId, From, To, limit: 50);

        Assert.Empty(world.Handler.Requests);
    }

    [Fact]
    public async Task RangeReadLeavesOutMessagesOutsideTheRange()
    {
        var world = RoomWithMessagesAroundTheRange();

        var transcript = await world.Operations.GetRangeAsync(RoomId, From, To, limit: 50);

        Assert.Equal(new[] { "m-inside" }, transcript.Messages.Select(m => m.Id).ToArray());
    }

    [Fact]
    public async Task RangeAnswerCarriesTheLowerBoundOfCoverage()
    {
        var world = RoomWithMessagesAroundTheRange();

        var transcript = await world.Operations.GetRangeAsync(RoomId, From, To, limit: 50);

        Assert.Equal(TestWorld.Now.AddDays(-30), transcript.CoverageFrom);
    }

    /// <summary>
    /// The upper bound is the room's <c>MAX(ts)</c> and not the end of the requested range: an
    /// empty range inside covered history has to be readable as "nothing was written"
    /// (SPEC §4, §11).
    /// </summary>
    [Fact]
    public async Task RangeAnswerCarriesTheUpperBoundOfCoverageOfTheWholeRoom()
    {
        var world = RoomWithMessagesAroundTheRange();

        var transcript = await world.Operations.GetRangeAsync(RoomId, From, To, limit: 50);

        Assert.Equal(TestWorld.Now.AddDays(-1), transcript.CoverageTo);
    }

    private static TestWorld RoomWithMessagesAroundTheRange()
    {
        var world = new TestWorld();
        world.AddRoom(
            RoomId,
            syncedFrom: TestWorld.Now.AddDays(-30),
            checkedAt: TestWorld.Now.AddHours(-1));

        world.Messages.Upsert(CacheRows.Message("m-before", roomId: RoomId, ts: From.AddDays(-1)));
        world.Messages.Upsert(CacheRows.Message("m-inside", roomId: RoomId, ts: From.AddDays(1)));
        world.Messages.Upsert(CacheRows.Message("m-after", roomId: RoomId, ts: TestWorld.Now.AddDays(-1)));

        return world;
    }
}
