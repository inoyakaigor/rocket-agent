using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — the CLI surface of <c>rocket-reader</c>. One core, two shapes: the commands are
/// the MCP tools under the same names and the same arguments, the rendering is the one
/// <see cref="OutputFormat"/>, the exit code is zero on success and non-zero on a refusal, and
/// the text of a refusal goes to stderr so that stdout stays parseable as the answer.
/// </summary>
public sealed class CliSurfaceTests
{
    private const string RoomId = "room-crm-frontend";

    /// <summary>
    /// The same names as the MCP tools (SPEC §11). A command the other surface does not have
    /// makes the two surfaces two interfaces, and the agent's instructions right for only one.
    /// </summary>
    [Fact]
    public void CliCommandsCarryTheSameNamesAsTheMcpTools()
    {
        var world = WorldWithOneRoom();

        Assert.Equal(
            new McpSurface(world.Operations, world.Settings).Tools
                .Select(tool => tool.Name)
                .Order(StringComparer.Ordinal),
            Cli(world).Commands.Select(command => command.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// And the same arguments, required-ness included: an argument optional on one surface and
    /// demanded on the other is the same drift one step down.
    /// </summary>
    [Fact]
    public void CliCommandsCarryTheSameArgumentsAsTheMcpToolOfTheSameName()
    {
        var world = WorldWithOneRoom();
        var tools = new McpSurface(world.Operations, world.Settings).Tools;

        Assert.Equal(
            tools.ToDictionary(tool => tool.Name, Signature),
            Cli(world).Commands.ToDictionary(command => command.Name, Signature));
    }

    /// <summary>Success is exit code zero — SPEC §11.</summary>
    [Fact]
    public async Task SuccessfulCommandExitsWithZero()
    {
        var result = await Cli(WorldWithOneRoom()).RunAsync(["list_rooms"]);

        Assert.Equal(0, result.ExitCode);
    }

    /// <summary>
    /// A refusal of the core is a non-zero code: the caller checks the code before it reads a
    /// line, and a zero here would pass an empty answer off as an answer.
    /// </summary>
    [Fact]
    public async Task RefusedCommandExitsWithNonZeroCode()
    {
        var result = await Cli(WorldWithOneRoom()).RunAsync(
            ["get_history", "--room", "room-nobody-has-seen", "--limit", "50"]);

        Assert.NotEqual(0, result.ExitCode);
    }

    /// <summary>The text of the refusal is on stderr (SPEC §11).</summary>
    [Fact]
    public async Task RefusalTextGoesToStderr()
    {
        var result = await Cli(WorldWithOneRoom()).RunAsync(
            ["get_history", "--room", "room-nobody-has-seen", "--limit", "50"]);

        Assert.Contains("room-nobody-has-seen", result.Stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// And not on stdout: the caller parses stdout as the transcript, and an error line in it
    /// would be read back as part of the answer.
    /// </summary>
    [Fact]
    public async Task RefusalLeavesStdoutEmpty()
    {
        var result = await Cli(WorldWithOneRoom()).RunAsync(
            ["get_history", "--room", "room-nobody-has-seen", "--limit", "50"]);

        Assert.Equal(string.Empty, result.Stdout.Trim());
    }

    /// <summary>
    /// An unknown command is an answer with a non-zero code, not an exception escaping the
    /// process: a stack trace on stderr is not a message anybody can act on.
    /// </summary>
    [Fact]
    public async Task UnknownCommandExitsWithNonZeroCodeInsteadOfThrowing()
    {
        var result = await Cli(WorldWithOneRoom()).RunAsync(["get_hisory", "--room", RoomId]);

        Assert.NotEqual(0, result.ExitCode);
    }

    /// <summary>A missing required argument is the same kind of answer, not a throw.</summary>
    [Fact]
    public async Task MissingRequiredArgumentExitsWithNonZeroCodeInsteadOfThrowing()
    {
        var result = await Cli(WorldWithOneRoom()).RunAsync(["get_thread"]);

        Assert.NotEqual(0, result.ExitCode);
    }

    /// <summary>
    /// And it names the argument that is missing — the caller has to know which one to add
    /// without reading our source.
    /// </summary>
    [Fact]
    public async Task MissingRequiredArgumentNamesTheArgumentItIsMissing()
    {
        var result = await Cli(WorldWithOneRoom()).RunAsync(["get_thread"]);

        Assert.Contains("tmid", result.Stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// Lists are a table, and it is the table of the one renderer (SPEC §11) — the CLI has no
    /// layout of its own, or the two surfaces would disagree about what a room line holds.
    /// </summary>
    [Fact]
    public async Task ListRoomsPrintsTheTableOfTheOneRenderer()
    {
        var world = WorldWithOneRoom();

        var result = await Cli(world).RunAsync(["list_rooms"]);

        Assert.Equal(OutputFormat.Rooms(world.Operations.ListRooms(), world.Settings), result.Stdout.TrimEnd('\n', '\r'));
    }

    /// <summary>
    /// Messages are the transcript of the same renderer, truncation marks and coverage header
    /// included (SPEC §11).
    /// </summary>
    [Fact]
    public async Task GetHistoryPrintsTheTranscriptOfTheOneRenderer()
    {
        var world = WorldWithOneRoom();
        var expected = OutputFormat.Transcript(
            await world.Operations.GetHistoryAsync(RoomId, 50),
            world.Settings);

        var result = await Cli(world).RunAsync(["get_history", "--room", RoomId, "--limit", "50"]);

        Assert.Equal(expected.Text, result.Stdout.TrimEnd('\n', '\r'));
    }

    /// <summary>
    /// The output encoding is UTF-8 and it is stated outright (SPEC §11): the caller takes the
    /// answer as bytes, so the console code page must not get a say in it.
    /// </summary>
    [Fact]
    public void CliDeclaresUtf8AsItsOutputEncoding()
    {
        Assert.Equal("utf-8", CliSurface.OutputEncoding.WebName);
    }

    /// <summary>
    /// Cyrillic and emoji reach the agent unbroken. Mangled glyphs in a legacy console are the
    /// human's display problem, but a lossy encoding here is data loss.
    /// </summary>
    [Fact]
    public async Task CyrillicAndEmojiSurviveTheOutputEncoding()
    {
        var world = new TestWorld();
        world.Rooms.Save(CacheRows.Room(RoomId) with { Fname = "Отчёты 📊" });

        var result = await Cli(world).RunAsync(["list_rooms"]);
        var bytes = CliSurface.OutputEncoding.GetBytes(result.Stdout);

        Assert.Contains("Отчёты 📊", CliSurface.OutputEncoding.GetString(bytes), StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §11 caps "one whole answer of the client", and a search renders one transcript per
    /// room it touched. The budget therefore belongs to the answer, not to each group: spending
    /// it per group lets the total run past the ceiling by as many times as there are rooms —
    /// and the point of the ceiling is that the caller's output is not silently cut somewhere
    /// downstream.
    /// </summary>
    [Fact]
    public async Task SearchAcrossRoomsFitsTheWholeAnswerIntoTheBudget()
    {
        var world = new TestWorld(new WatcherSettings { OutputMaxChars = 900 });

        for (var room = 0; room < 6; room++)
        {
            var roomId = $"room-{room}";
            world.AddRoom(
                roomId,
                syncedFrom: TestWorld.Now.AddDays(-90),
                checkedAt: TestWorld.Now.AddSeconds(-1));

            for (var message = 0; message < 5; message++)
            {
                world.Messages.Upsert(CacheRows.Message(
                    $"msg-{room}-{message}",
                    roomId: roomId,
                    ts: TestWorld.Now.AddMinutes(-message - 1),
                    text: new string('я', 200)));
            }
        }

        var result = await Cli(world).RunAsync(["search_messages", "--query", "я", "--limit", "30"]);

        // Not vacuous: an empty answer would fit any ceiling. There is far more matching text
        // than the budget, so the answer has to be both non-empty and cut.
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Stdout);
        Assert.True(
            result.Stdout.Length <= world.Settings.OutputMaxChars,
            $"ответ {result.Stdout.Length} символов при потолке {world.Settings.OutputMaxChars}");
    }

    private static CliSurface Cli(TestWorld world) => new(world.Operations, world.Settings);

    /// <summary>Name and required-ness of every argument, in a shape two surfaces can be compared by.</summary>
    private static string Signature(McpToolDescriptor tool) =>
        string.Join(
            ", ",
            tool.Arguments
                .Select(argument => $"{argument.Name}:{argument.Required}")
                .Order(StringComparer.Ordinal));

    /// <summary>A fresh room with one cached message — enough for any read to answer.</summary>
    /// <summary>
    /// The header of a search result names the room, exactly as get_history does. It printed the
    /// identifier instead, because the per-room freshness a search is built from carried no
    /// name — and an identifier is the one thing about a room the person did not ask with.
    /// </summary>
    [Fact]
    public async Task SearchPrintsTheRoomNameInTheHeader()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1), fname: "CRM-Frontend");
        world.Messages.Upsert(
            CacheRows.Message("msg-root", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-4), text: "Отчёт за июль"));

        var result = await Cli(world).RunAsync(["search_messages", "--query", "отчёт", "--limit", "10"]);

        Assert.StartsWith("# CRM-Frontend", result.Stdout, StringComparison.Ordinal);
    }

    private static TestWorld WorldWithOneRoom()
    {
        var world = new TestWorld();
        world.AddRoom(
            RoomId,
            syncedFrom: TestWorld.Now.AddDays(-90),
            checkedAt: TestWorld.Now.AddSeconds(-1));

        world.Messages.Upsert(
            CacheRows.Message("msg-root", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-4), text: "раз"));

        return world;
    }
}
