using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — <c>retry_run(id)</c>, putting a fallen run back into the queue.
///
/// A run is raised once, by a new message (SPEC §9), so a run that failed stays failed for
/// good: there is no second message to raise it again. The runs that failed while the executor
/// had no tools of its own would pass today, and until now there was nothing to reach them
/// with.
///
/// A retry is a new <c>pending</c> row over the same subject and nothing else — the watcher
/// picks it up on its next tick (SPEC §10). The old row and its report are left exactly as they
/// are: why the last attempt fell is the only thing that separates "try again" from "try
/// blindly".
/// </summary>
public sealed class RetryRunTests
{
    private const string RoomId = "room-crm-frontend";

    private const string MessageId = "Lvb2x2cCDJZWcMiT9";

    [Fact]
    public void ARetryQueuesANewRunOverTheSameSubject()
    {
        var world = Fallen();

        var retried = world.Operations.RetryRun(world.Runs.All().Single().Id);

        Assert.Equal(MessageId, retried.Run.Subject);
        Assert.Equal(RunStatus.Pending, retried.Run.Status);
    }

    /// <summary>
    /// A new row and not the old one turned back to <c>pending</c>: SPEC §11 keeps the history,
    /// and the report of the failed attempt is the part worth keeping.
    /// </summary>
    [Fact]
    public void TheFailedRunKeepsItsStatusAndItsReport()
    {
        var world = Fallen();
        var fallen = world.Runs.All().Single();

        world.Operations.RetryRun(fallen.Id);

        var kept = world.Runs.Find(fallen.Id)!;
        Assert.Equal(RunStatus.Failed, kept.Status);
        Assert.Equal(fallen.Report, kept.Report);
    }

    [Fact]
    public void TheQueuedRunIsARowOfItsOwn()
    {
        var world = Fallen();
        var fallen = world.Runs.All().Single();

        var retried = world.Operations.RetryRun(fallen.Id);

        Assert.Equal(2, world.Runs.All().Count);
        Assert.NotEqual(fallen.Id, retried.Run.Id);
    }

    /// <summary>
    /// Nothing is carried over from the fallen run: the classifier names the category again
    /// (SPEC §10), and a row that opened with the old verdict would claim a decision this
    /// attempt never made.
    /// </summary>
    [Fact]
    public void TheQueuedRunCarriesNoVerdictOfTheOldOne()
    {
        var world = Fallen();

        var retried = world.Operations.RetryRun(world.Runs.All().Single().Id);

        Assert.Equal(AgentCategory.Unclassified, retried.Run.Category);
        Assert.Null(retried.Run.Mode);
    }

    /// <summary>
    /// The one safeguard against "call retry_run fifty times": a second call while the first is
    /// still waiting changes nothing and says so. Repeating the same retry has to cost nothing —
    /// no counter per run, which is why this check is the whole of it.
    /// </summary>
    [Fact]
    public void ASecondRetryQueuesNothing()
    {
        var world = Fallen();
        var fallen = world.Runs.All().Single();

        var first = world.Operations.RetryRun(fallen.Id);
        var second = world.Operations.RetryRun(fallen.Id);

        Assert.Equal(2, world.Runs.All().Count);
        Assert.Equal(first.Run.Id, second.Run.Id);
    }

    /// <summary>
    /// And the answer says it queued nothing. An answer that read the same as the first call
    /// would leave the caller believing it had just raised a second run.
    /// </summary>
    [Fact]
    public void TheSecondRetrySaysTheRunIsAlreadyInTheQueue()
    {
        var world = Fallen();
        var fallen = world.Runs.All().Single();

        world.Operations.RetryRun(fallen.Id);
        var second = world.Operations.RetryRun(fallen.Id);

        Assert.False(second.Queued);
        Assert.Contains("уже", second.Line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run the watcher has already picked up blocks the retry too. <c>running</c> means the
    /// classifier is talking to the model right now, and a second row over the same message
    /// would pay for the same answer twice.
    /// </summary>
    [Fact]
    public void ARunningRunOverTheSameSubjectBlocksTheRetry()
    {
        var world = Fallen();
        var fallen = world.Runs.All().Single();
        world.Runs.Add(Run(RunStatus.Running));

        var retried = world.Operations.RetryRun(fallen.Id);

        Assert.False(retried.Queued);
        Assert.Equal(2, world.Runs.All().Count);
    }

    /// <summary>
    /// SPEC §11: the answer names the run the way <c>list_runs</c> names it — the room, the
    /// author and the first line of the message. A bare id says none of who, where or about
    /// what.
    /// </summary>
    [Fact]
    public void TheAnswerNamesTheRunTheWayListRunsDoes()
    {
        var world = Fallen();

        var retried = world.Operations.RetryRun(world.Runs.All().Single().Id);

        Assert.Equal("CRM-Frontend", retried.Run.Room);
        Assert.Equal("o.popov", retried.Run.Author);
        Assert.Equal("нужен аппрув на MR", retried.Run.Gist);
    }

    /// <summary>An id with no row behind it is a refusal naming it, never a quiet no-op (SPEC §11).</summary>
    [Fact]
    public void AnUnknownIdIsRefusedByName()
    {
        var refusal = Assert.Throws<UnknownRunException>(() => Fallen().Operations.RetryRun(9999));

        Assert.Contains("9999", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A summary run points at a room and not at a message (SPEC §10), and the queue classifies
    /// messages: a <c>pending</c> row over a room id would be picked up on the next tick and
    /// fail with "message is not in the cache". Refused here rather than queued to fail there —
    /// a run raised to die is worse than no run.
    /// </summary>
    [Fact]
    public void ASummaryRunIsRefusedRatherThanQueuedToFail()
    {
        var world = Fallen();
        var digest = world.Runs.Add(Run(RunStatus.Failed) with { SubjectId = RoomId, Category = "digest" });

        Assert.Throws<InvalidOperationException>(() => world.Operations.RetryRun(digest.Id));
        Assert.Equal(2, world.Runs.All().Count);
    }

    /// <summary>
    /// SPEC §11.1, and the user's own decision: this one is on the release surface. The runs
    /// that need it are on the machine of the person who reads them, not on a debug build he
    /// starts by hand.
    /// </summary>
    [Fact]
    public void TheReleaseSurfaceOffersRetryRun() =>
        Assert.Contains("retry_run", Mcp(Fallen()).Tools.Select(tool => tool.Name));

    [Fact]
    public void RetryRunDeclaresTheIdItCannotWorkWithout()
    {
        var id = Assert.Single(
            Mcp(Fallen()).Tools.Single(tool => tool.Name == "retry_run").Arguments);

        Assert.True(id is { Name: "id", Required: true });
    }

    /// <summary>
    /// The MCP answer travels as structures like every other one (SPEC §11), plus the one line
    /// that says what happened — an empty success would leave the agent unable to tell "queued"
    /// from "already queued".
    /// </summary>
    [Fact]
    public async Task TheMcpSurfaceAnswersWithTheRunAndTheLine()
    {
        var world = Fallen();

        var result = await Mcp(world).InvokeAsync(
            "retry_run",
            new Dictionary<string, string?> { ["id"] = world.Runs.All().Single().Id.ToString() });

        Assert.False(result.IsError);
        Assert.Equal(MessageId, Assert.Single(result.RunList!).Subject);
        Assert.NotNull(result.Line);
    }

    [Fact]
    public async Task TheMcpRefusalOfAnUnknownRunNamesTheId()
    {
        var result = await Mcp(Fallen()).InvokeAsync(
            "retry_run",
            new Dictionary<string, string?> { ["id"] = "9999" });

        Assert.True(result.IsError);
        Assert.Contains("9999", result.ErrorMessage!, StringComparison.Ordinal);
    }

    /// <summary>
    /// The CLI carries the same command with the same argument (SPEC §11), and prints the run
    /// through the shared table — the room, the author and the gist, not a bare id.
    /// </summary>
    [Fact]
    public async Task TheCliPrintsWhatItQueuedAndNamesTheRun()
    {
        var world = Fallen();

        var result = await Cli(world).RunAsync(
            ["retry_run", "--id", world.Runs.All().First().Id.ToString()]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("CRM-Frontend", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("o.popov", result.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCliRefusalOfAnUnknownRunNamesTheId()
    {
        var result = await Cli(Fallen()).RunAsync(["retry_run", "--id", "9999"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("9999", result.Stderr, StringComparison.Ordinal);
    }

    private static McpSurface Mcp(TestWorld world) => new(world.Operations, world.Settings);

    private static CliSurface Cli(TestWorld world) => new(world.Operations, world.Settings);

    /// <summary>
    /// One room, one message addressed to the user, and one run over it that fell — the state
    /// commit 4402e74 left a whole batch of runs in.
    /// </summary>
    private static TestWorld Fallen()
    {
        var world = new TestWorld();
        var room = world.AddRoom(RoomId);
        world.Rooms.Save(room with { Name = "rsFvkNbHZwKALX4xK", Fname = "CRM-Frontend" });

        world.Messages.Upsert(new CachedMessage
        {
            Id = MessageId,
            RoomId = RoomId,
            Author = "o.popov",
            Ts = TestWorld.Now.AddMinutes(-20),
            UpdatedAt = TestWorld.Now.AddMinutes(-20),
            Text = "нужен аппрув на MR\nвторая строка, которой в таблице быть не должно",
            MentionsMe = MentionsMeState.Personal,
            Raw = "{}",
        });

        world.Runs.Add(Run(RunStatus.Failed));
        return world;
    }

    private static AgentRun Run(RunStatus status) => new()
    {
        Id = 0,
        SubjectId = MessageId,
        Category = "action",
        Mode = "execute",
        Status = status,
        Report = "executor: разрешение не выдано",
        StartedAt = TestWorld.Now.AddMinutes(-19),
        FinishedAt = status is RunStatus.Failed ? TestWorld.Now.AddMinutes(-18) : null,
    };
}
