using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10 — the classifier named something outside the list, or said <c>unclassified</c>
/// outright. Both end the same way: the run is recorded as <c>unclassified</c> with no mode, it
/// waits for the human, and nothing acts.
///
/// The last rule of the section is the load-bearing one: the watcher does not write itself a new
/// category. A client that invented categories as it went would quietly grow a policy nobody
/// approved — and <c>execute</c> is one of the modes it could give itself.
/// </summary>
public sealed class UnclassifiedCategoryTests
{
    private const string RoomId = "room-dm-petrov";
    private const string SubjectId = "msg-odd-one";
    private const string Explanation = "не похоже ни на одну из категорий: это личная просьба";

    /// <summary>
    /// A name outside <c>settings.ini</c> and the word <c>unclassified</c> are one case: neither
    /// names a category we have, so neither can be acted on (SPEC §10).
    /// </summary>
    [Theory]
    [InlineData("escalate")]
    [InlineData(AgentCategory.Unclassified)]
    public async Task ACategoryTheSettingsDoNotKnowIsRecordedAsUnclassified(string named)
    {
        var world = new TestWorld();

        var run = await RanAsync(world, named);

        Assert.Equal(AgentCategory.Unclassified, run.Category);
    }

    /// <summary>
    /// SPEC §4: <c>mode</c> is <c>NULL</c> for <c>unclassified</c>. Filling it with anything —
    /// even <c>notify</c> — would claim a decision that was never made.
    /// </summary>
    [Fact]
    public async Task AnUnrecognisedCategoryLeavesTheModeEmpty()
    {
        var world = new TestWorld();

        var run = await RanAsync(world, "escalate");

        Assert.Null(run.Mode);
    }

    [Fact]
    public async Task AnUnrecognisedCategoryEndsWaitingForTheUser()
    {
        var world = new TestWorld();

        var run = await RanAsync(world, "escalate");

        Assert.Equal(RunStatus.WaitingUser, run.Status);
    }

    [Fact]
    public async Task AnUnrecognisedCategoryDoesNotStartTheExecutor()
    {
        var world = new TestWorld();

        await RanAsync(world, "escalate");

        Assert.Empty(world.Agent.Executed);
    }

    /// <summary>
    /// SPEC §10: the report of such a run is the classifier's own explanation — otherwise the
    /// human is asked to decide with nothing to decide on.
    /// </summary>
    [Fact]
    public async Task TheClassifiersExplanationBecomesTheReport()
    {
        var world = new TestWorld();

        var run = await RanAsync(world, "escalate");

        Assert.Equal(Explanation, run.Report);
    }

    /// <summary>
    /// SPEC §10: a new category is added to <c>settings.ini</c> by the user himself, after an
    /// explicit question. The list the run went through must be the same list afterwards.
    /// </summary>
    [Fact]
    public async Task TheWatcherDoesNotWriteTheUnknownCategoryIntoItsSettings()
    {
        var world = new TestWorld();
        var before = world.AgentSettings.Categories.Select(c => c.Name).ToList();

        await RanAsync(world, "escalate");

        Assert.Equal(before, world.AgentSettings.Categories.Select(c => c.Name));
    }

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
