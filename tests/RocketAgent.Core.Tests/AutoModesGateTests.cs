using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/22 — the categories turn on gradually, because the trust they need is not the same.
/// <c>digest</c> reads and retells, <c>notify</c> ends in a line of text and a toast, and
/// <c>execute</c> lets a message out of a chat set the agent going.
///
/// The gate stands between the two steps of SPEC §10: the classifier runs always, so a stopped
/// run still says what it was and what it would have been for. That is the whole point — first
/// you read the verdicts, then you allow.
/// </summary>
public sealed class AutoModesGateTests
{
    private const string RoomId = "room-dm-petrov";
    private const string SubjectId = "msg-do-the-thing";
    private const string Explanation = "просят перевыкатить стенд — это действие";

    /// <summary>
    /// The mode the request came from: an agent acting on its own on a message it read in a chat
    /// is the thing that is switched on deliberately or not at all.
    /// </summary>
    [Fact]
    public async Task AModeOutsideTheListNeverReachesTheExecutor()
    {
        var world = Gated(CategoryMode.Digest, CategoryMode.Notify);

        await RanAsync(world, "action");

        Assert.Empty(world.Agent.Executed);
    }

    /// <summary>
    /// And the classifier did run: a run that was stopped is one a person can judge, which it
    /// would not be if the category were unknown.
    /// </summary>
    [Fact]
    public async Task TheStoppedRunStillCarriesWhatTheClassifierNamed()
    {
        var world = Gated(CategoryMode.Digest, CategoryMode.Notify);

        var run = await RanAsync(world, "action");

        Assert.Equal("action", run.Category);
        Assert.Equal("execute", run.Mode);
        Assert.Single(world.Agent.Classified);
    }

    /// <summary>
    /// <c>waiting_user</c> and not <c>done</c> or <c>failed</c>: the work was neither carried out
    /// nor broken, and a person has to decide which it should be.
    /// </summary>
    [Fact]
    public async Task TheStoppedRunWaitsForTheUser()
    {
        var world = Gated(CategoryMode.Digest, CategoryMode.Notify);

        var run = await RanAsync(world, "action");

        Assert.Equal(RunStatus.WaitingUser, run.Status);
    }

    /// <summary>
    /// The report names the mode that stopped it and keeps the classifier's own explanation. One
    /// without the other is useless: the mode alone does not say what the agent would have done,
    /// and the explanation alone reads as if the run simply failed to do it.
    /// </summary>
    [Fact]
    public async Task TheReportNamesTheModeAndKeepsTheExplanation()
    {
        var world = Gated(CategoryMode.Digest, CategoryMode.Notify);

        var run = await RanAsync(world, "action");

        Assert.Contains("execute", run.Report, StringComparison.Ordinal);
        Assert.Contains("auto_modes", run.Report, StringComparison.Ordinal);
        Assert.Contains(Explanation, run.Report, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the explanation comes first, because the narrower of the two readers decides the
    /// order: a toast shows about three lines, and with the rule in front every one of them went
    /// to the same boilerplate while the sentence saying what the message was about got cut.
    /// </summary>
    [Fact]
    public async Task TheExplanationComesBeforeTheRule()
    {
        var world = Gated(CategoryMode.Digest, CategoryMode.Notify);

        var run = await RanAsync(world, "action");

        Assert.StartsWith(Explanation, run.Report, StringComparison.Ordinal);
        Assert.True(
            run.Report!.IndexOf(Explanation, StringComparison.Ordinal)
            < run.Report.IndexOf("auto_modes", StringComparison.Ordinal));
    }

    /// <summary>An allowed mode is untouched by any of this and runs as it always did.</summary>
    [Fact]
    public async Task AnAllowedModeIsCarriedOutAsBefore()
    {
        var world = Gated(CategoryMode.Execute);

        var run = await RanAsync(world, "action");

        Assert.Single(world.Agent.Executed);
        Assert.Equal(RunStatus.Done, run.Status);
    }

    /// <summary>
    /// The gate covers all four modes and not only the two that start an executor. A list that
    /// meant «these two, plus digest and notify whatever you write» would be a setting that does
    /// not say what it does — and «watch everything, carry out nothing» is a state worth being
    /// able to ask for while the verdicts are still being read.
    /// </summary>
    [Fact]
    public async Task AnEmptyListCarriesOutNothingAtAll()
    {
        var world = Gated();

        var run = await RanAsync(world, "notice");

        Assert.Equal(RunStatus.WaitingUser, run.Status);
        Assert.Empty(world.Agent.Executed);
    }

    private static TestWorld Gated(params CategoryMode[] allowed) =>
        new(agent: TestWorld.SpecAgent with { AutoModes = allowed });

    private static async Task<AgentRun> RanAsync(TestWorld world, string named)
    {
        var room = world.AddRoom(RoomId, RoomKind.Direct);
        var message = await world.IncomingAsync(ServerJson.Message(
            SubjectId,
            RoomId,
            TestWorld.Now.AddMinutes(-1)));

        world.Agent.Verdict = new ClassifierVerdict { Category = named, Reason = Explanation };

        var queued = world.Agents.Enqueue(await world.Mentions.UpsertAsync(message, room))!;
        return await world.Agents.RunAsync(queued);
    }
}
