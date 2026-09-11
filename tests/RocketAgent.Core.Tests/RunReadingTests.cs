using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11, the two operations that read what the watcher did — <c>list_runs(since?, category?,
/// status?)</c> and <c>get_run(id)</c>, in the core both surfaces stand on.
///
/// The digest lives here too and nowhere else: §11 says outright that
/// <c>list_runs(category='digest', since=…)</c> <b>is</b> the digest, and that there is no
/// separate assembly-and-delivery mechanism to build.
/// </summary>
public sealed class RunReadingTests
{
    [Fact]
    public void ListRunsHandsBackTheRunsThatWereRecorded()
    {
        var world = Recorded();

        Assert.Equal(4, world.Operations.ListRuns().Count);
    }

    /// <summary>
    /// <c>since</c> is what makes the digest a digest of a period rather than of all time.
    /// </summary>
    [Fact]
    public void ListRunsSinceLeavesOutRunsThatStartedEarlier()
    {
        var world = Recorded();

        var kept = world.Operations.ListRuns(since: TestWorld.Now.AddHours(-2))
            .Select(entry => entry.Id)
            .ToHashSet();

        // The filter is on queued_at, which the readable line does not carry: it is when the
        // subject entered the queue, not how long the run took (docs/bugs/14). Checked against
        // the store instead, which has both moments.
        Assert.DoesNotContain(
            world.Runs.All().Where(run => run.QueuedAt < TestWorld.Now.AddHours(-2)),
            run => kept.Contains(run.Id));
    }

    [Fact]
    public void ListRunsSinceKeepsTheRunsInsideThePeriod()
    {
        var world = Recorded();

        var runs = world.Operations.ListRuns(since: TestWorld.Now.AddHours(-2));

        Assert.Equal(2, runs.Count);
    }

    [Fact]
    public void ListRunsCategoryKeepsOnlyThatCategory()
    {
        var world = Recorded();

        var runs = world.Operations.ListRuns(category: "digest");

        Assert.All(runs, run => Assert.Equal("digest", run.Category));
    }

    [Fact]
    public void ListRunsStatusKeepsOnlyThatStatus()
    {
        var world = Recorded();

        var runs = world.Operations.ListRuns(status: RunStatus.WaitingUser);

        Assert.All(runs, run => Assert.Equal(RunStatus.WaitingUser, run.Status));
    }

    /// <summary>The three filters narrow together, they do not replace one another.</summary>
    [Fact]
    public void TheThreeFiltersNarrowTogether()
    {
        var world = Recorded();

        var runs = world.Operations.ListRuns(
            since: TestWorld.Now.AddHours(-2),
            category: "digest",
            status: RunStatus.Done);

        Assert.Equal(["digest-recent"], runs.Select(run => run.Subject));
    }

    /// <summary>
    /// SPEC §11: the digest is this call and nothing else. The test is here so that adding a
    /// delivery mechanism of its own later has to break something first.
    /// </summary>
    [Fact]
    public async Task TheDigestIsReadThroughListRunsAndNotThroughAMechanismOfItsOwn()
    {
        var world = new TestWorld();
        world.AddRoom("room-infra-alerts-p2", attention: RoomAttention.Digest);
        world.Messages.Upsert(CacheRows.Message(
            "msg-alert",
            roomId: "room-infra-alerts-p2",
            ts: TestWorld.Now.AddMinutes(-20),
            text: "диск на 91%"));

        await world.Agents.RunDigestsAsync();

        var digest = world.Operations.ListRuns(
            since: TestWorld.Now.AddHours(-24),
            category: "digest");

        Assert.Single(digest);
    }

    [Fact]
    public void GetRunHandsBackTheRunTheIdNames()
    {
        var world = Recorded();
        var recorded = world.Runs.All().First();

        Assert.Equal(recorded.Id, world.Operations.GetRun(recorded.Id).Id);
    }

    /// <summary>
    /// The report is the point of the operation: SPEC §10 puts the classifier's own words there
    /// and SPEC §11 makes that text what the human reads.
    /// </summary>
    [Fact]
    public void GetRunCarriesTheReportOfTheRun()
    {
        var world = Recorded();
        var recorded = world.Runs.All().First();

        Assert.Equal(recorded.Report, world.Operations.GetRun(recorded.Id).Report);
    }

    /// <summary>
    /// An id with no row behind it is a refusal. An empty answer would read as "the run finished
    /// with nothing to say", and the agent would act on a report nobody wrote.
    /// </summary>
    [Fact]
    public void GetRunOfAnUnknownIdRefusesInsteadOfAnsweringEmpty()
    {
        var world = Recorded();

        Assert.Throws<UnknownRunException>(() => world.Operations.GetRun(9_999));
    }

    /// <summary>And the refusal names the id, so the caller can see what it asked for.</summary>
    [Fact]
    public void TheRefusalOfGetRunNamesTheIdItWasAskedFor()
    {
        var world = Recorded();

        var refusal = Assert.Throws<UnknownRunException>(() => world.Operations.GetRun(9_999));

        Assert.Contains("9999", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Four runs: two inside the last two hours and two older, spread over categories and
    /// statuses so every filter has something to leave out.
    /// </summary>
    private static TestWorld Recorded()
    {
        var world = new TestWorld();

        world.Runs.Add(Run("action-old", "action", "execute", RunStatus.Done, TestWorld.Now.AddDays(-2)));
        world.Runs.Add(Run("digest-old", "digest", "digest", RunStatus.Done, TestWorld.Now.AddDays(-1)));
        world.Runs.Add(Run("digest-recent", "digest", "digest", RunStatus.Done, TestWorld.Now.AddMinutes(-30)));
        world.Runs.Add(Run("question-recent", "question", "ask", RunStatus.WaitingUser, TestWorld.Now.AddMinutes(-10)));

        return world;
    }

    private static AgentRun Run(
        string messageId,
        string category,
        string mode,
        RunStatus status,
        DateTimeOffset startedAt) => new()
        {
            Id = 0,
            SubjectId = messageId,
            Category = category,
            Mode = mode,
            Status = status,
            Report = $"отчёт прогона {messageId}",
            QueuedAt = startedAt,
            StartedAt = startedAt,
            FinishedAt = startedAt.AddSeconds(41),
        };
}
