using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10 — a failure of either step is <c>failed</c> with the error text in <c>report</c>.
///
/// The text is the point. A run that ends <c>failed</c> with an empty report says a message was
/// looked at and something went wrong, which is indistinguishable from every other way a message
/// can go unanswered — and the row is the only place that difference survives.
/// </summary>
public sealed class AgentFailureTests
{
    private const string RoomId = "room-dm-petrov";
    private const string SubjectId = "msg-that-broke";
    private const string ClassifierError = "classifier exited with 127: claude not found";
    private const string ExecutorError = "executor exited with 1: no such branch";

    [Fact]
    public async Task AFailingClassifierEndsTheRunFailed()
    {
        var world = new TestWorld();
        world.Agent.ClassifierFailure = new InvalidOperationException(ClassifierError);

        var run = await RanAsync(world);

        Assert.Equal(RunStatus.Failed, run.Status);
    }

    [Fact]
    public async Task AFailingClassifierPutsItsErrorTextInTheReport()
    {
        var world = new TestWorld();
        world.Agent.ClassifierFailure = new InvalidOperationException(ClassifierError);

        var run = await RanAsync(world);

        Assert.Contains(ClassifierError, run.Report ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailingExecutorEndsTheRunFailed()
    {
        var world = new TestWorld();
        world.Agent.ExecutorFailure = new InvalidOperationException(ExecutorError);

        var run = await RanAsync(world);

        Assert.Equal(RunStatus.Failed, run.Status);
    }

    [Fact]
    public async Task AFailingExecutorPutsItsErrorTextInTheReport()
    {
        var world = new TestWorld();
        world.Agent.ExecutorFailure = new InvalidOperationException(ExecutorError);

        var run = await RanAsync(world);

        Assert.Contains(ExecutorError, run.Report ?? string.Empty, StringComparison.Ordinal);
    }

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
