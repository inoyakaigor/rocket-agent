using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §6, §11 — the reader digs backwards when the range asked for begins below coverage
/// (docs/bugs/13).
///
/// The user's model of the two binaries: the reader is the tool one works the chat with, the
/// watcher is automation, and the database is a <b>cache</b> — its absence means "slower", not
/// "impossible". The old rule read the other way round: coverage began wherever the watcher's
/// background walk had reached, and a question about last month against a room it had not dug
/// through returned a successful answer holding nothing. Nothing in that answer said why.
///
/// The budget is the difference from the watcher's walk. There somebody is not waiting, so a
/// page a tick is right; here a person asked and is holding still, so the bound is per
/// operation: <c>reader_max_pages</c>.
/// </summary>
public sealed class ReachBackTests
{
    private const string RoomId = "room-crm-frontend";

    private static readonly DateTimeOffset Month = TestWorld.Now.AddDays(-30);

    [Fact]
    public async Task ARangeBelowCoverageDigsBackwards()
    {
        var world = Walking(pages: 1);

        await Ask(world, from: Month);

        Assert.NotEmpty(world.HistoryRequests());
    }

    /// <summary>
    /// And what it dug is in the answer. This is the whole point: the same question used to come
    /// back empty and successful.
    /// </summary>
    [Fact]
    public async Task WhatWasDugUpIsInTheAnswer()
    {
        var world = Walking(pages: 1);

        var transcript = await Ask(world, from: Month);

        Assert.NotEmpty(transcript.Messages);
        Assert.Equal(TranscriptSource.Server, transcript.Source);
    }

    /// <summary>
    /// The walk stops at <c>reader_max_pages</c>. A room with a year of history behind it must
    /// not turn one question into a hundred requests.
    /// </summary>
    [Fact]
    public async Task TheWalkStopsAtTheBudget()
    {
        var world = Walking(pages: 99, maxPages: 3);

        await Ask(world, from: Month);

        Assert.Equal(3, world.HistoryRequests().Count);
    }

    /// <summary>
    /// A short answer is not a silent one: the coverage bounds travel with every transcript
    /// (SPEC §11), so "we stopped digging" is visible as coverage that does not reach the range.
    /// </summary>
    [Fact]
    public async Task ABudgetedStopLeavesCoverageShortAndSaysSo()
    {
        var world = Walking(pages: 99, maxPages: 1);

        var transcript = await Ask(world, from: Month);

        Assert.NotNull(transcript.CoverageFrom);
        Assert.True(transcript.CoverageFrom > Month);
    }

    /// <summary>
    /// History ending stops it too, and earlier than the budget — there is nothing older to ask
    /// for, and a short page is the only signal the server gives (SPEC §6, §12.3).
    /// </summary>
    [Fact]
    public async Task TheWalkStopsWhenHistoryEnds()
    {
        // No full page at all, so the very first answer is the short one. The walk cannot learn
        // that history ended any earlier than that: a full page means "ask again".
        var world = Walking(pages: 0, maxPages: 5);

        await Ask(world, from: Month);

        Assert.Single(world.HistoryRequests());
        Assert.True(world.Rooms.Get(RoomId).BackfillDone);
    }

    /// <summary>
    /// Asked again, the same question costs nothing: the first walk moved coverage past the
    /// range, so the cache now answers it. The database is a cache — the second question is the
    /// fast one.
    /// </summary>
    [Fact]
    public async Task TheSecondAskCostsNothing()
    {
        var world = Walking(pages: 1);
        await Ask(world, from: Month);
        var after = world.HistoryRequests().Count;

        await Ask(world, from: Month);

        Assert.Equal(after, world.HistoryRequests().Count);
    }

    /// <summary>
    /// A range whose lower bound is already covered digs nothing. Losing this would put a
    /// request behind every question about last week.
    /// </summary>
    [Fact]
    public async Task ARangeInsideCoverageDigsNothing()
    {
        var world = Walking(pages: 99);
        world.Rooms.Save(world.Rooms.Get(RoomId) with { SyncedFrom = Month.AddDays(-1) });

        await Ask(world, from: Month);

        Assert.Empty(world.HistoryRequests());
    }

    /// <summary>
    /// An ignored room is not dug through, by the same rule that keeps it out of the tail: the
    /// ban is policy and not a watcher detail, or one question would walk around it (SPEC §6).
    /// </summary>
    [Fact]
    public async Task AnIgnoredRoomIsNotDugThrough()
    {
        var world = Walking(pages: 99, attention: RoomAttention.Ignore);

        await Ask(world, from: Month);

        Assert.Empty(world.HistoryRequests());
    }

    private static Task<RoomTranscript> Ask(TestWorld world, DateTimeOffset from) =>
        world.Operations.GetRangeAsync(RoomId, from, TestWorld.Now.AddHours(-3), limit: 50);

    /// <summary>
    /// A room with no coverage of its own and a server holding <paramref name="pages"/> full
    /// pages of history behind it.
    /// </summary>
    private static TestWorld Walking(
        int pages,
        int maxPages = 5,
        RoomAttention attention = RoomAttention.Mentions)
    {
        var world = new TestWorld(new WatcherSettings { ReaderMaxPages = maxPages });

        // checked_at inside the freshness window, so the tail is not fetched and every request
        // the test counts is the walk's (SPEC §6).
        world.AddRoom(RoomId, attention: attention, checkedAt: TestWorld.Now);

        var served = 0;
        world.Fake.History = (roomId, _) =>
        {
            var full = served++ < pages;

            return ServerJson.HistoryPage(
                roomId,
                TestWorld.Now.AddDays(-1 - served),
                full ? RocketLimits.HistoryPageCount : RocketLimits.HistoryPageCount - 1,
                idPrefix: $"p{served}");
        };

        return world;
    }
}
