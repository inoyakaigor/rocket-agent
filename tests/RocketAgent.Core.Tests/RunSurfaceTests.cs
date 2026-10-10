using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11: one core, two surfaces — an MCP tool and a CLI command with the same name and the
/// same arguments. <c>list_runs</c> and <c>get_run</c> are two of the nine operations of the
/// table, so a surface that serves the other seven is serving most of a promise and not all.
///
/// «Объявленное обязано работать» cuts the other way too: now that the core answers these two,
/// leaving them off the list means the agent never sees the results of the watcher at all — and
/// the digest, which §11 defines as <c>list_runs(category='digest')</c>, would be unreachable.
/// </summary>
public sealed class RunSurfaceTests
{
    /// <summary>The ten operations of the SPEC §11 table — no eleventh, and none missing.</summary>
    private static readonly string[] SpecOperations =
    [
        "list_rooms",
        "get_history",
        "get_thread",
        "search_messages",
        "resolve_message",
        "get_file",
        "list_runs",
        "get_run",
        "retry_run",
        "close_run",
    ];

    [Fact]
    public void TheMcpSurfaceRegistersEveryOperationOfTheSpecTable()
    {
        var surface = Mcp(Recorded());

        Assert.Equal(
            SpecOperations.Order(),
            surface.Tools.Select(tool => tool.Name).Order());
    }

    /// <summary>
    /// And the CLI carries the same names — SPEC §11 gives the two shapes one set of commands
    /// and one set of arguments, so a command missing on one side makes them two interfaces.
    /// </summary>
    [Fact]
    public void TheCliSurfaceCarriesEveryOperationOfTheSpecTable()
    {
        var surface = Cli(Recorded());

        Assert.Equal(
            SpecOperations.Order(),
            surface.Commands.Select(command => command.Name).Order());
    }

    /// <summary>
    /// SPEC §11 spells the signature out: <c>list_runs(since?, category?, status?)</c>. Three
    /// optional filters, and no argument beyond them — a declared argument the core ignores
    /// tells the agent it narrowed a read it did not narrow.
    /// </summary>
    [Fact]
    public void ListRunsDeclaresTheThreeFiltersOfTheSpec()
    {
        var surface = Mcp(Recorded());

        Assert.Equal(
            new[] { "category", "since", "status" },
            Tool(surface, "list_runs").Arguments.Select(argument => argument.Name).Order());
    }

    [Fact]
    public void EveryFilterOfListRunsIsOptional()
    {
        var surface = Mcp(Recorded());

        Assert.DoesNotContain(Tool(surface, "list_runs").Arguments, argument => argument.Required);
    }

    /// <summary>And <c>get_run(id)</c> takes exactly the one argument, required.</summary>
    [Fact]
    public void GetRunDeclaresTheIdItCannotWorkWithout()
    {
        var surface = Mcp(Recorded());

        var id = Assert.Single(Tool(surface, "get_run").Arguments);

        Assert.True(id is { Name: "id", Required: true });
    }

    [Fact]
    public async Task TheMcpSurfaceServesListRuns()
    {
        var result = await Mcp(Recorded()).InvokeAsync("list_runs", NoArguments);

        Assert.False(result.IsError);
    }

    /// <summary>
    /// The lines travel as structures, like <c>list_rooms</c> does: the table belongs to the CLI.
    /// </summary>
    [Fact]
    public async Task TheMcpSurfaceHandsTheRunsOverAsStructures()
    {
        var result = await Mcp(Recorded()).InvokeAsync("list_runs", NoArguments);

        Assert.Equal(4, result.RunList!.Count);
    }

    [Fact]
    public async Task TheMcpFiltersReachTheCore()
    {
        var result = await Mcp(Recorded()).InvokeAsync(
            "list_runs",
            new Dictionary<string, string?> { ["category"] = "digest" });

        Assert.Equal(
            ["digest-old", "digest-recent"],
            result.RunList!.Select(run => run.Subject).Order());
    }

    /// <summary>
    /// <c>status</c> arrives as the text the schema stores and <c>list_runs</c> renders —
    /// <c>waiting_user</c>, not <c>WaitingUser</c> (SPEC §4).
    /// </summary>
    [Fact]
    public async Task TheStatusFilterTakesTheSpellingOfTheSchema()
    {
        var result = await Mcp(Recorded()).InvokeAsync(
            "list_runs",
            new Dictionary<string, string?> { ["status"] = "waiting_user" });

        Assert.Equal(["question-recent"], result.RunList!.Select(run => run.Subject));
    }

    [Fact]
    public async Task TheMcpSurfaceServesGetRun()
    {
        var world = Recorded();
        var recorded = world.Runs.All().First();

        var result = await Mcp(world).InvokeAsync(
            "get_run",
            new Dictionary<string, string?> { ["id"] = recorded.Id.ToString() });

        Assert.Equal(recorded.Id, Assert.Single(result.RunList!).Id);
    }

    /// <summary>
    /// docs/bugs/27 — and it serves the report, which is the thing <c>get_run</c> is asked for.
    /// Its own description promises «текст, который оставил классификатор или исполнитель», and
    /// what came back was the same table line <c>list_runs</c> gives: for a failed run, the fact
    /// that it failed without the reason.
    ///
    /// Measured 2 October: six runs failed in a row and the reasons — a tool that exited one
    /// with an error, and a tool that was not on disk at all — had to be read out of SQLite by
    /// hand.
    /// </summary>
    [Fact]
    public async Task GetRunServesTheReportAndNotOnlyTheTableLine()
    {
        var world = Recorded();
        var recorded = world.Runs.All().First();

        var result = await Mcp(world).InvokeAsync(
            "get_run",
            new Dictionary<string, string?> { ["id"] = recorded.Id.ToString() });

        Assert.Equal(recorded.Report, result.Report);
    }

    /// <summary>
    /// And <c>list_runs</c> does not, which is the other half of the decision: a report is
    /// unbounded text, and one per line is the answer docs/bugs/10 exists to prevent.
    /// </summary>
    [Fact]
    public async Task ListRunsCarriesNoReports()
    {
        var result = await Mcp(Recorded()).InvokeAsync("list_runs", NoArguments);

        Assert.Null(result.Report);
    }

    /// <summary>
    /// A report longer than <c>output_max_chars</c> is cut, and the cut is visible. Silently
    /// shortening it is what SPEC §10 refuses for a summary, for the same reason: an answer that
    /// does not say it was shortened is a lie about completeness.
    /// </summary>
    [Fact]
    public async Task AReportLongerThanTheCeilingIsCutAndSaysSo()
    {
        var world = Recorded();
        var recorded = world.Runs.All().First();
        world.Runs.Save(recorded with { Report = new string('я', world.Settings.OutputMaxChars + 500) });

        var result = await Mcp(world).InvokeAsync(
            "get_run",
            new Dictionary<string, string?> { ["id"] = recorded.Id.ToString() });

        Assert.EndsWith(OutputFormat.BodyCutMark, result.Report!, StringComparison.Ordinal);
        Assert.Equal(
            world.Settings.OutputMaxChars + OutputFormat.BodyCutMark.Length,
            result.Report!.Length);
    }

    /// <summary>
    /// An unknown id comes back as a tool error and never as an empty success — SPEC §11 again:
    /// the agent cannot tell an empty answer from a refusal.
    /// </summary>
    [Fact]
    public async Task GetRunOfAnUnknownIdComesBackAsAToolError()
    {
        var result = await Mcp(Recorded()).InvokeAsync(
            "get_run",
            new Dictionary<string, string?> { ["id"] = "9999" });

        Assert.Contains("9999", result.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §11: lists are a table, and this one is rendered by the very
    /// <see cref="OutputFormat.Runs"/> the format tests pin down — a layout invented in the CLI
    /// would make the two surfaces disagree about what a line holds.
    /// </summary>
    [Fact]
    public async Task TheCliRendersListRunsThroughTheSharedRunsTable()
    {
        var world = Recorded();

        var result = await Cli(world).RunAsync(["list_runs"]);

        Assert.Equal(OutputFormat.Runs(world.Operations.ListRuns(), world.Settings), result.Stdout);
    }

    [Fact]
    public async Task TheCliListRunsSucceeds()
    {
        var result = await Cli(Recorded()).RunAsync(["list_runs"]);

        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task TheCliFiltersRunsByCategory()
    {
        var world = Recorded();

        var result = await Cli(world).RunAsync(["list_runs", "--category", "digest"]);

        Assert.Equal(
            OutputFormat.Runs(world.Operations.ListRuns(category: "digest"), world.Settings),
            result.Stdout);
    }

    /// <summary>
    /// <c>get_run</c> exists for the report and the report alone (SPEC §10, §11), so the report
    /// has to be in what the command prints.
    /// </summary>
    [Fact]
    public async Task TheCliGetRunPrintsTheReportOfTheRun()
    {
        var world = Recorded();
        var recorded = world.Runs.All().First();

        var result = await Cli(world).RunAsync(["get_run", "--id", recorded.Id.ToString()]);

        Assert.Contains(recorded.Report!, result.Stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// A refusal is a readable line on stderr and never a stack trace — and it names the id, so
    /// the caller does not have to read our source to see what was asked for (SPEC §11).
    /// </summary>
    [Fact]
    public async Task TheCliRefusalOfAnUnknownRunNamesTheId()
    {
        var result = await Cli(Recorded()).RunAsync(["get_run", "--id", "9999"]);

        Assert.Contains("9999", result.Stderr ?? string.Empty, StringComparison.Ordinal);
    }

    private static readonly IReadOnlyDictionary<string, string?> NoArguments =
        new Dictionary<string, string?>();

    private static McpToolDescriptor Tool(McpSurface surface, string name) =>
        surface.Tools.SingleOrDefault(tool => tool.Name == name)
        ?? throw new InvalidOperationException($"the surface registers no '{name}' (SPEC §11)");

    private static McpSurface Mcp(TestWorld world) => new(world.Operations, world.Settings);

    private static CliSurface Cli(TestWorld world) => new(world.Operations, world.Settings);

    /// <summary>The same four runs as <see cref="RunReadingTests"/>, spread over categories.</summary>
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
