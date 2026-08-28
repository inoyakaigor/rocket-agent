using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10, the ceiling on one summary: no more than <c>digest_max</c> messages go in, and when
/// the batch is cut, the report says so — «молча укоротить сводку значит соврать о полноте».
///
/// The two facts are separate on purpose: how many entered, and out of how many. A report that
/// only names the first reads as a complete summary of a quiet period.
/// </summary>
public sealed class DigestTruncationTests
{
    private const string RoomId = "room-infra-alerts-p2";

    /// <summary>Small enough to read in a failure message, and the same rule as 300.</summary>
    private const int DigestMax = 10;

    private const int Accumulated = 25;

    [Fact]
    public async Task TheBatchHoldsNoMoreThanDigestMax()
    {
        var world = Loaded(Accumulated);

        await world.Agents.RunDigestsAsync();

        Assert.Equal(DigestMax, world.Agent.Digested.Single().Messages.Count);
    }

    /// <summary>
    /// The number that was cut down from travels with the batch. Without it the report could
    /// not state completeness even if it wanted to — nothing downstream knows the period held
    /// more.
    /// </summary>
    [Fact]
    public async Task TheCutBatchStillNamesHowManyThePeriodHeld()
    {
        var world = Loaded(Accumulated);

        await world.Agents.RunDigestsAsync();

        Assert.Equal(Accumulated, world.Agent.Digested.Single().AccumulatedMessages);
    }

    /// <summary>
    /// SPEC §10: the cut is announced in the report itself, which is what a human reads through
    /// <c>list_runs(category='digest')</c> (SPEC §11).
    /// </summary>
    [Fact]
    public async Task TheReportOfACutDigestSaysHowManyMessagesEntered()
    {
        var world = Loaded(Accumulated);

        var run = (await world.Agents.RunDigestsAsync()).Single();

        Assert.Contains(DigestMax.ToString(), run.Report ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReportOfACutDigestSaysOutOfHowMany()
    {
        var world = Loaded(Accumulated);

        var run = (await world.Agents.RunDigestsAsync()).Single();

        Assert.Contains(Accumulated.ToString(), run.Report ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// And an uncut summary announces nothing: the report is the classifier's explanation and
    /// nothing else, or every digest would carry a line about a ceiling it never hit.
    /// </summary>
    [Fact]
    public async Task AnUncutDigestReportIsTheClassifiersExplanationAndNothingElse()
    {
        var world = Loaded(DigestMax - 1);
        world.Agent.DigestVerdict = new ClassifierVerdict
        {
            Category = "digest",
            Reason = "за сутки: тихо",
        };

        var run = (await world.Agents.RunDigestsAsync()).Single();

        Assert.Equal("за сутки: тихо", run.Report);
    }

    /// <summary>
    /// Which end is dropped is the same choice SPEC §11 makes for an overflowing answer: whole
    /// records go from the <b>old</b> end, because the recent end is what the summary is about.
    /// </summary>
    [Fact]
    public async Task TheBatchKeepsTheNewestMessagesAndDropsTheOldest()
    {
        var world = Loaded(Accumulated);

        await world.Agents.RunDigestsAsync();

        Assert.Equal(
            $"msg-digest-{Accumulated - 1}",
            world.Agent.Digested.Single().Messages[^1].Id);
    }

    [Fact]
    public async Task TheOldestMessagesAreTheOnesLeftOut()
    {
        var world = Loaded(Accumulated);

        await world.Agents.RunDigestsAsync();

        Assert.DoesNotContain(
            world.Agent.Digested.Single().Messages,
            message => message.Id == "msg-digest-0");
    }

    /// <summary>A room holding fewer than the ceiling hands over everything it has.</summary>
    [Fact]
    public async Task ABatchUnderTheCeilingIsHandedOverWhole()
    {
        var world = Loaded(DigestMax - 1);

        await world.Agents.RunDigestsAsync();

        Assert.Equal(DigestMax - 1, world.Agent.Digested.Single().Messages.Count);
    }

    private static TestWorld Loaded(int messages)
    {
        var world = new TestWorld(new WatcherSettings { DigestMax = DigestMax });
        world.AddRoom(RoomId, attention: RoomAttention.Digest);

        for (var index = 0; index < messages; index++)
        {
            world.Messages.Upsert(CacheRows.Message(
                $"msg-digest-{index}",
                roomId: RoomId,
                ts: TestWorld.Now.AddMinutes(-messages + index),
                text: $"строка {index}"));
        }

        return world;
    }
}
