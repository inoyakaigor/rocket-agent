using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11, «объявленное обязано работать» — the MCP surface registers only what it can serve,
/// and declares only the arguments that act on something. A tool in the list is a promise: the
/// agent will see it and call it, and a "not implemented yet" refusal it cannot tell apart from
/// a breakage, so it spends a turn working around a tool that was never there.
/// </summary>
public sealed class McpDeclarationHonestyTests
{
    private const string RoomId = "room-crm-frontend";

    /// <summary>
    /// Every registered tool answers as itself. A refusal saying the tool is not registered
    /// means the list promised an operation the surface cannot serve.
    /// </summary>
    [Fact]
    public async Task EveryRegisteredToolIsServedRatherThanRefusedAsUnregistered()
    {
        var surface = Surface(WorldWithOneRoom());
        var unservable = new List<string>();

        foreach (var tool in surface.Tools)
        {
            var result = await surface.InvokeAsync(tool.Name, RequiredArguments(tool));

            if (result.IsError && result.ErrorMessage?.Contains("not registered", StringComparison.Ordinal) == true)
            {
                unservable.Add(tool.Name);
            }
        }

        Assert.Empty(unservable);
    }

    /// <summary>
    /// <c>list_rooms</c> is the one operation of the §11 table that the existing stores already
    /// cover, so it is served rather than refused.
    /// </summary>
    [Fact]
    public async Task ListRoomsIsServedBySurfaceThatRegistersIt()
    {
        var result = await Surface(WorldWithOneRoom()).InvokeAsync("list_rooms", NoArguments);

        Assert.False(result.IsError);
    }

    /// <summary>
    /// And it hands the lines over as structures, the way the whole MCP surface does — the
    /// rendering into a table belongs to the CLI (SPEC §11).
    /// </summary>
    [Fact]
    public async Task ListRoomsToolHandsItsLinesOverAsStructures()
    {
        var result = await Surface(WorldWithOneRoom()).InvokeAsync("list_rooms", NoArguments);

        Assert.Equal(RoomId, Assert.Single(result.RoomList!).RoomId);
    }

    /// <summary>
    /// <c>before</c> is declared exactly when the read acts on it. Declaring an argument the
    /// core ignores tells the agent it narrowed a read it did not narrow, and it will trust the
    /// answer as the older part of the room.
    /// </summary>
    [Fact]
    public async Task GetHistoryDeclaresTheBeforeArgumentOnlyIfItActsOnIt()
    {
        var world = WorldWithThreeCachedMessages();
        var surface = Surface(world);

        var declared = surface.Tools
            .Single(tool => tool.Name == "get_history")
            .Arguments
            .Any(argument => argument.Name == "before");

        var result = await surface.InvokeAsync("get_history", new Dictionary<string, string?>
        {
            ["room"] = RoomId,
            ["limit"] = "50",
            ["before"] = RocketTime.ToIso(TestWorld.Now.AddMinutes(-90)),
        });

        var acted = result.Messages!.All(message => message.Ts < TestWorld.Now.AddMinutes(-90));

        Assert.Equal(declared, acted);
    }

    private static readonly IReadOnlyDictionary<string, string?> NoArguments =
        new Dictionary<string, string?>();

    /// <summary>
    /// Every required argument of the schema, filled with a value that exists in the world —
    /// the call has to reach the operation, not stumble on a missing argument first.
    /// </summary>
    private static Dictionary<string, string?> RequiredArguments(McpToolDescriptor tool) =>
        tool.Arguments
            .Where(argument => argument.Required)
            .ToDictionary(argument => argument.Name, argument => (string?)Sample(argument.Name));

    private static string Sample(string argument) => argument switch
    {
        "room" => RoomId,
        "limit" => "50",
        "tmid" => "msg-root",
        "query" => "раз",
        "url_or_id" => "msg-root",
        "file_id" => "file-report-pdf",
        "id" => "1",
        _ => "1",
    };

    private static McpSurface Surface(TestWorld world) => new(world.Operations, world.Settings);

    /// <summary>A fresh room holding one message, which is also a thread root and a file owner.</summary>
    /// <summary>
    /// docs/bugs/19 — every tool that reads the chat says which system it reads. The description
    /// is what an agent decides by, and twice in a row a work session was asked about «чат по
    /// задаче» and never reached Rocket.Chat: «список комнат кэша» did not read as the place the
    /// team's correspondence lives.
    /// </summary>
    [Fact]
    public void EveryChatToolNamesRocketChatInItsDescription()
    {
        string[] chatTools = ["list_rooms", "get_history", "get_thread", "search_messages", "resolve_message", "get_file"];

        var silent = new McpSurface(WorldWithOneRoom().Operations, new WatcherSettings()).Tools
            .Where(tool => chatTools.Contains(tool.Name, StringComparer.Ordinal))
            .Where(tool => !tool.Description.Contains("Rocket.Chat", StringComparison.Ordinal))
            .Select(tool => tool.Name)
            .ToList();

        Assert.Empty(silent);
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

    private static TestWorld WorldWithThreeCachedMessages()
    {
        var world = WorldWithOneRoom();

        world.Messages.Upsert(
            CacheRows.Message("msg-old", roomId: RoomId, ts: TestWorld.Now.AddHours(-4), text: "давно"));
        world.Messages.Upsert(
            CacheRows.Message("msg-new", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-1), text: "только что"));

        return world;
    }
}
