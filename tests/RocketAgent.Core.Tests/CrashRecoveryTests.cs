using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10 — a run that was in flight when the process died.
///
/// Found on the live cache: run 54 sat at <c>running</c> from 5 September onwards. The process
/// had been gone for four days; the row had not noticed. §10 has three endings and none of them
/// is "still going since last week", so a row in that state is a row nobody will ever look at
/// again — and it had to be cleared by hand with an UPDATE against the database.
///
/// Not resumed, on the user's instruction: a run that died mid-flight is not worth continuing,
/// it is worth recording. What matters is that the reason is written down rather than guessed at
/// later from a timestamp.
/// </summary>
public sealed class CrashRecoveryTests
{
    [Fact]
    public void ARunLeftRunningIsClosedAsFailed()
    {
        var world = new TestWorld();
        var abandoned = Abandoned(world);

        world.Agents.RecoverAsync().GetAwaiter().GetResult();

        Assert.Equal(RunStatus.Failed, world.Runs.Find(abandoned.Id)!.Status);
    }

    /// <summary>
    /// With the reason in the report and the moment in <c>finished_at</c>. A row closed silently
    /// would read as a run that finished having found nothing to say.
    /// </summary>
    [Fact]
    public void TheReasonAndTheEndingMomentAreWritten()
    {
        var world = new TestWorld();
        var abandoned = Abandoned(world);

        world.Agents.RecoverAsync().GetAwaiter().GetResult();

        var closed = world.Runs.Find(abandoned.Id)!;
        Assert.Contains("процесс", closed.Report!, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(closed.FinishedAt);
    }

    /// <summary>
    /// A queued run is left alone. <c>pending</c> means "nobody has looked at it yet", which is
    /// exactly true after a crash and is the state the queue is built to resume from — forty of
    /// them were waiting on the live cache while the watcher was off.
    /// </summary>
    [Fact]
    public void AQueuedRunIsLeftAlone()
    {
        var world = new TestWorld();
        var queued = world.Runs.Add(Run(RunStatus.Pending));

        world.Agents.RecoverAsync().GetAwaiter().GetResult();

        Assert.Equal(RunStatus.Pending, world.Runs.Find(queued.Id)!.Status);
    }

    /// <summary>And so is everything already finished, whichever way it finished.</summary>
    [Theory]
    [InlineData(RunStatus.Done)]
    [InlineData(RunStatus.WaitingUser)]
    [InlineData(RunStatus.Failed)]
    public void AFinishedRunIsLeftAlone(RunStatus status)
    {
        var world = new TestWorld();
        var finished = world.Runs.Add(Run(status));

        world.Agents.RecoverAsync().GetAwaiter().GetResult();

        Assert.Equal(status, world.Runs.Find(finished.Id)!.Status);
    }

    /// <summary>
    /// It says so in the log, once per run. A watcher that quietly cleaned up after a crash would
    /// hide the crash — and the crash is the thing worth knowing about (SPEC §2).
    /// </summary>
    [Fact]
    public void TheRecoveryIsLogged()
    {
        var world = new TestWorld();
        Abandoned(world);

        world.Agents.RecoverAsync().GetAwaiter().GetResult();

        Assert.Single(world.Log.Messages, line => line.Contains("running", StringComparison.Ordinal));
    }

    private static AgentRun Abandoned(TestWorld world) => world.Runs.Add(Run(RunStatus.Running));

    private static AgentRun Run(RunStatus status) => new()
    {
        Id = 0,
        SubjectId = "msg-1",
        Category = "action",
        Mode = "execute",
        Status = status,
        StartedAt = TestWorld.Now.AddDays(-4),
    };
}
