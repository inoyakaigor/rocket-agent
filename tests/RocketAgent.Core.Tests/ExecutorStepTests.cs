using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10, step 2 — <c>[agent] executor</c> runs by the <c>mode</c> of the category the
/// classifier named, and by nothing else.
///
/// The split into two steps is the permission control of the whole client: the classifier only
/// names a category, and the one thing that acts outward starts only for <c>execute</c> and
/// <c>ask</c>. A <c>notify</c> that quietly started the executor would turn "мне надо просто
/// знать" into an action nobody asked for.
/// </summary>
public sealed class ExecutorStepTests
{
    private const string RoomId = "room-dm-petrov";
    private const string SubjectId = "msg-to-run";

    [Theory]
    [InlineData("action")]
    [InlineData("question")]
    public async Task TheExecutorRunsForTheTwoModesThatAllowIt(string category)
    {
        var world = new TestWorld();

        await RanAsync(world, category);

        Assert.Single(world.Agent.Executed);
    }

    [Theory]
    [InlineData("notice")]
    [InlineData("digest")]
    public async Task TheExecutorDoesNotRunForTheModesThatForbidIt(string category)
    {
        var world = new TestWorld();

        await RanAsync(world, category);

        Assert.Empty(world.Agent.Executed);
    }

    /// <summary>
    /// And the run is not left hanging because nothing was started: SPEC §10 closes both of
    /// those modes as <c>done</c>.
    /// </summary>
    [Theory]
    [InlineData("notice")]
    [InlineData("digest")]
    public async Task AModeWithoutAnExecutorStillClosesTheRunAsDone(string category)
    {
        var world = new TestWorld();

        var run = await RanAsync(world, category);

        Assert.Equal(RunStatus.Done, run.Status);
    }

    [Fact]
    public async Task TheExecutorRunsTheCommandFromTheAgentSection()
    {
        var world = new TestWorld();

        await RanAsync(world, "action");

        Assert.Equal(world.AgentSettings.Executor, world.Agent.Executed.Single().Command);
    }

    /// <summary>
    /// SPEC §10: the classifier is not given the right to act, so nothing may reach the outside
    /// world before it has named a category. The order of the two calls is where that shows.
    /// </summary>
    [Fact]
    public async Task TheExecutorNeverStartsBeforeTheClassifierHasAnswered()
    {
        var world = new TestWorld();

        await RanAsync(world, "action");

        Assert.Equal(
            new[] { RecordingAgentRunner.Classify, RecordingAgentRunner.Execute },
            world.Agent.Calls);
    }

    /// <summary>SPEC §10: <c>execute</c> ends <c>done</c>, and it ends with a report.</summary>
    [Fact]
    public async Task ExecuteEndsTheRunDoneWithWhatTheExecutorReported()
    {
        var world = new TestWorld();
        world.Agent.Report = "стенд поднят, ссылка в треде";

        var run = await RanAsync(world, "action");

        Assert.Equal((RunStatus.Done, "стенд поднят, ссылка в треде"), (run.Status, run.Report));
    }

    /// <summary>
    /// <c>ask</c> runs the executor too, but it ends waiting for the human — the executor there
    /// gathers context and says what is wanted, it does not finish the job (SPEC §10).
    /// </summary>
    [Fact]
    public async Task AskEndsTheRunWaitingForTheUser()
    {
        var world = new TestWorld();

        var run = await RanAsync(world, "question");

        Assert.Equal(RunStatus.WaitingUser, run.Status);
    }

    private static async Task<AgentRun> RanAsync(TestWorld world, string category)
    {
        var room = world.AddRoom(RoomId, RoomKind.Direct);
        var message = await world.IncomingAsync(ServerJson.Message(
            SubjectId,
            RoomId,
            TestWorld.Now.AddMinutes(-1),
            text: "подними стенд crm-frontend, пожалуйста"));

        world.Agent.Verdict = new ClassifierVerdict { Category = category, Reason = "по описанию категории" };

        var queued = world.Agents.Enqueue(await world.Mentions.UpsertAsync(message, room))!;
        return await world.Agents.RunAsync(queued);
    }
}
