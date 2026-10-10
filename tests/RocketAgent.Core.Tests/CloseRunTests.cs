using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/34 — <c>close_run</c>, the one status this client never writes by itself.
///
/// A run lands in <c>waiting_user</c> when the watcher has gone as far as a background process
/// can; the person then takes over, and nothing recorded that they did. Measured 10 October: 33
/// runs waiting, 21 of them from September — two thirds of the pile was noise to read past every
/// time the list was opened.
/// </summary>
public sealed class CloseRunTests
{
    [Fact]
    public void ARunWaitingForTheUserCanBeClosed()
    {
        var world = Recorded();
        var waiting = Waiting(world);

        var result = world.Operations.CloseRun(waiting.Id);

        Assert.True(result.Closed);
        Assert.Equal(RunStatus.Closed, world.Runs.Find(waiting.Id)!.Status);
    }

    /// <summary>
    /// Closing twice costs nothing and is not a failure — the same safeguard <c>retry_run</c>
    /// has, and for the same reason: a caller that read it as one would go looking for another
    /// way to do what is already done.
    /// </summary>
    [Fact]
    public void ClosingAnAlreadyClosedRunChangesNothing()
    {
        var world = Recorded();
        var waiting = Waiting(world);

        world.Operations.CloseRun(waiting.Id, "разобрал");
        var again = world.Operations.CloseRun(waiting.Id);

        Assert.False(again.Closed);
        Assert.Equal(RunStatus.Closed, world.Runs.Find(waiting.Id)!.Status);
        Assert.Single(
            world.Runs.Find(waiting.Id)!.Report!.Split("# закрыто человеком:", StringSplitOptions.None),
            part => part.Contains("разобрал", StringComparison.Ordinal));
    }

    /// <summary>
    /// The note is added to the report and never replaces it: the classifier's words are what
    /// the row was for, and a person writing «уже сделал сам» is adding to the record.
    /// </summary>
    [Fact]
    public void TheNoteIsAppendedAndTheReportSurvives()
    {
        var world = Recorded();
        var waiting = Waiting(world);
        var before = waiting.Report;

        world.Operations.CloseRun(waiting.Id, "уже сделал сам 9 окт");

        var report = world.Runs.Find(waiting.Id)!.Report!;

        Assert.StartsWith(before!, report, StringComparison.Ordinal);
        Assert.Contains("уже сделал сам 9 окт", report, StringComparison.Ordinal);
    }

    /// <summary>Without a note the report is byte for byte what it was.</summary>
    [Fact]
    public void WithoutANoteTheReportIsUntouched()
    {
        var world = Recorded();
        var waiting = Waiting(world);
        var before = waiting.Report;

        world.Operations.CloseRun(waiting.Id);

        Assert.Equal(before, world.Runs.Find(waiting.Id)!.Report);
    }

    /// <summary>
    /// A run the watcher has not finished with is refused: it is about to write that row, so
    /// closing it would be a decision about work nobody has seen — and the row would be
    /// overwritten anyway.
    /// </summary>
    [Theory]
    [InlineData(RunStatus.Pending)]
    [InlineData(RunStatus.Running)]
    public void AnUnfinishedRunIsRefused(RunStatus status)
    {
        var world = Recorded();
        var waiting = Waiting(world);
        world.Runs.Save(waiting with { Status = status });

        var refusal = Assert.Throws<InvalidOperationException>(
            () => world.Operations.CloseRun(waiting.Id));

        Assert.Contains(RunStatuses.ToRaw(status), refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An id with no row behind it is a refusal and never an empty success — SPEC §11, the same
    /// rule <c>get_run</c> follows.
    /// </summary>
    [Fact]
    public void AnUnknownIdIsRefused()
    {
        Assert.Throws<UnknownRunException>(() => Recorded().Operations.CloseRun(9999));
    }

    /// <summary>
    /// And a closed run is filtered for by the word the row stores, so a person can go look at
    /// what they closed (SPEC §4, §11).
    /// </summary>
    [Fact]
    public void AClosedRunIsFoundByItsOwnStatus()
    {
        var world = Recorded();
        var waiting = Waiting(world);

        world.Operations.CloseRun(waiting.Id);

        Assert.Equal("closed", RunStatuses.ToRaw(RunStatus.Closed));
        Assert.Equal(
            [waiting.Id],
            world.Operations.ListRuns(status: RunStatus.Closed).Select(run => run.Id));
    }

    /// <summary>A run that is no longer waiting is out of the pile the skill reads.</summary>
    [Fact]
    public void AClosedRunNoLongerShowsAmongTheWaitingOnes()
    {
        var world = Recorded();
        var waiting = Waiting(world);

        world.Operations.CloseRun(waiting.Id);

        Assert.DoesNotContain(
            world.Operations.ListRuns(status: RunStatus.WaitingUser),
            run => run.Id == waiting.Id);
    }

    private static AgentRun Waiting(TestWorld world) =>
        world.Runs.All().First(run => run.Status == RunStatus.WaitingUser);

    private static TestWorld Recorded()
    {
        var world = new TestWorld();

        world.Runs.Add(new AgentRun
        {
            Id = 0,
            SubjectId = "msg-waiting",
            Category = "question",
            Mode = "ask",
            Status = RunStatus.WaitingUser,
            Report = "нужен твой ответ про аппрув",
            QueuedAt = TestWorld.Now.AddMinutes(-20),
            StartedAt = TestWorld.Now.AddMinutes(-20),
            FinishedAt = TestWorld.Now.AddMinutes(-19),
        });

        return world;
    }
}
