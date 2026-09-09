using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3, §10 — <c>executor_args</c>, the permissions step 2 runs with.
///
/// Measured on the live workspace: an executor started with no permissions of its own stops at
/// the first <c>glab</c> call with «ОТКАЗ: команда требует подтверждения», because a background
/// run has nobody to confirm it. Telling it the session is non-interactive — which the prompt
/// already does — does not help: it is not a misunderstanding, the command genuinely may not run.
///
/// The grant belongs to the category and not to the command, because the category is the only
/// place the difference in trust is written down: <c>execute</c> is the mode the user marked as
/// «do it», <c>ask</c> only gathers context for him.
/// </summary>
public sealed class ExecutorArgsTests
{
    private const string RoomId = "room-dm-petrov";
    private const string SubjectId = "msg-about-a-mr";

    private const string Executor = "claude -p";
    private const string ActionArgs = "--allowedTools \"Bash(glab:*) Read Grep\"";
    private const string QuestionArgs = "--allowedTools \"Read\"";

    /// <summary>
    /// A category that grants nothing leaves the command exactly as the ini spells it — down to
    /// the absence of a trailing space, so what runs is what the user can read in his own file.
    /// </summary>
    [Fact]
    public void ACategoryThatGrantsNothingLeavesTheCommandAlone() =>
        Assert.Equal(Executor, TestWorld.SpecAgent.ExecutorFor(Category(string.Empty)));

    [Fact]
    public void AGrantIsAppendedToTheCommand() =>
        Assert.Equal($"{Executor} {ActionArgs}", TestWorld.SpecAgent.ExecutorFor(Category(ActionArgs)));

    [Fact]
    public async Task AnExecuteCategoryCarriesItsOwnGrant()
    {
        var world = new TestWorld(agent: Graded());
        world.Agent.Verdict = new ClassifierVerdict { Category = "action", Reason = "надо сделать" };

        await RanAsync(world);

        Assert.Equal($"{Executor} {ActionArgs}", world.Agent.Executed.Single().Command);
    }

    /// <summary>
    /// Two categories, two grants: <c>action</c> may run <c>glab</c>, <c>question</c> may only
    /// read. The whole point of hanging the grant off the category is that these differ, so the
    /// pipeline must take the named category's own and not the first one the file has.
    /// </summary>
    [Fact]
    public async Task TheExecutorIsStartedWithTheGrantOfTheCategoryTheClassifierNamed()
    {
        var world = new TestWorld(agent: Graded());
        world.Agent.Verdict = new ClassifierVerdict { Category = "question", Reason = "спрашивают" };

        await RanAsync(world);

        Assert.Equal($"{Executor} {QuestionArgs}", world.Agent.Executed.Single().Command);
    }

    /// <summary>
    /// Step 1 is one command for every category (SPEC §10) — it classifies, it does not act — so
    /// nothing a category grants may reach it. Otherwise the tools meant for the half the user
    /// trusts would be handed to the half that runs over every message that mentions him.
    /// </summary>
    [Fact]
    public async Task TheClassifierIsNeverGrantedAnything()
    {
        var world = new TestWorld(agent: Graded());

        await RanAsync(world);

        Assert.Equal(TestWorld.SpecAgent.Classifier, world.Agent.Classified.Single().Command);
    }

    /// <summary>The four categories of SPEC §3, with <c>action</c> and <c>question</c> graded apart.</summary>
    private static AgentSettings Graded() => TestWorld.SpecAgent with
    {
        Categories = TestWorld.SpecAgent.Categories
            .Select(category => category.Name switch
            {
                "action" => category with { ExecutorArgs = ActionArgs },
                "question" => category with { ExecutorArgs = QuestionArgs },
                _ => category,
            })
            .ToList(),
    };

    private static AgentCategory Category(string args) => new()
    {
        Name = "action",
        Description = "надо сделать",
        Mode = CategoryMode.Execute,
        ExecutorArgs = args,
    };

    private static async Task<AgentRun> RanAsync(TestWorld world)
    {
        var room = world.AddRoom(RoomId, RoomKind.Direct);
        var message = await world.IncomingAsync(ServerJson.Message(
            SubjectId,
            RoomId,
            TestWorld.Now.AddMinutes(-1)));

        var queued = world.Agents.Enqueue(await world.Mentions.UpsertAsync(message, room))!;
        return await world.Agents.RunAsync(queued);
    }
}
