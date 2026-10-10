using System.Net;
using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — the MCP surface of <c>rocket-reader</c>. One core, two shapes: the tools are the
/// operations of the §11 table and nothing besides them. <c>set-room</c> lives on the other
/// binary and only as a CLI, because an agent reading untrusted message text must not be able to
/// widen what gets downloaded; the refusals of the core arrive as tool errors, and the truncation
/// marks and freshness travel out as data rather than as text.
/// </summary>
public sealed class McpSurfaceTests
{
    private const string RoomId = "room-crm-frontend";

    /// <summary>The nine operations of the SPEC §11 table, by the names the table gives them.</summary>
    private static readonly string[] ReadOperationNames =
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

    /// <summary>
    /// The operations of §11 and nothing besides them — no more, so nothing crept onto the
    /// surface unnoticed, and in particular nothing that writes to Rocket.Chat or widens what
    /// is downloaded from it: the writers in the table are <c>retry_run</c> and <c>close_run</c>, and both write a
    /// row of our own <c>agent_runs</c>. "No fewer" is the same demand read through §11
    /// «объявленное обязано работать»: the list may only omit an operation the surface does not
    /// serve, so every name it leaves out is invoked here and has to come back unregistered.
    /// </summary>
    [Fact]
    public async Task SurfaceRegistersExactlyTheReadOperationsOfTheSpec()
    {
        var surface = Surface(new TestWorld());
        var registered = surface.Tools.Select(tool => tool.Name).ToList();

        Assert.NotEmpty(registered);
        Assert.Empty(registered.Except(ReadOperationNames, StringComparer.Ordinal));

        foreach (var absent in ReadOperationNames.Except(registered, StringComparer.Ordinal))
        {
            var result = await surface.InvokeAsync(absent, new Dictionary<string, string?>());

            Assert.True(
                result.IsError
                && result.ErrorMessage?.Contains("not registered", StringComparison.Ordinal) == true,
                $"'{absent}' is served but not registered");
        }
    }

    /// <summary>
    /// The one operation that changes the collector's behaviour is not here. It is a human
    /// operation on <c>rocket-watcher</c>, and putting it in reach of an agent that reads
    /// untrusted text would let an injection widen the download (SPEC §11).
    /// </summary>
    [Fact]
    public void SetRoomIsNotRegisteredAsAnMcpTool()
    {
        var surface = Surface(new TestWorld());

        Assert.DoesNotContain(
            surface.Tools,
            tool => tool.Name.Contains("set", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// And no tool that changes the workspace either — the guard is the shape of the whole
    /// surface and not one blocked name, so a tool added later has to trip this test to appear
    /// (SPEC §11).
    ///
    /// <c>retry_run</c> passes it and is meant to: what it changes is a row of our own
    /// <c>agent_runs</c>, and the verbs above are the ones that would name an operation on
    /// Rocket.Chat or on what we download from it.
    /// </summary>
    [Fact]
    public void NoRegisteredToolNameCarriesAWritingVerb()
    {
        string[] writingVerbs = ["set", "update", "delete", "remove", "send", "post", "create", "mark"];
        var surface = Surface(new TestWorld());

        Assert.DoesNotContain(
            surface.Tools,
            tool => writingVerbs.Any(verb => tool.Name.Contains(verb, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The agent picks one of nine names by its description alone, so an undescribed tool turns
    /// the choice into a guess.
    /// </summary>
    [Fact]
    public void EveryRegisteredToolCarriesADescription()
    {
        var surface = Surface(new TestWorld());

        Assert.DoesNotContain(surface.Tools, tool => string.IsNullOrWhiteSpace(tool.Description));
    }

    /// <summary>
    /// <c>get_thread(tmid)</c> of the §11 table takes exactly one argument and cannot be called
    /// without it — so the schema says required.
    /// </summary>
    [Fact]
    public void GetThreadDeclaresItsTmidArgumentAsRequired()
    {
        var surface = Surface(new TestWorld());

        Assert.Contains(
            Tool(surface, "get_thread").Arguments,
            argument => argument.Name == "tmid" && argument.Required);
    }

    /// <summary>
    /// <c>search_messages(query, room?, limit)</c> marks <c>room</c> with a question mark, and
    /// the schema has to keep that distinction: a search over every room is the default.
    /// </summary>
    [Fact]
    public void SearchMessagesDeclaresItsRoomArgumentAsOptional()
    {
        var surface = Surface(new TestWorld());

        Assert.Contains(
            Tool(surface, "search_messages").Arguments,
            argument => argument.Name == "room" && !argument.Required);
    }

    /// <summary>
    /// The tool stands on the same <see cref="RocketAgent.Core.ReadOperations"/> as the CLI and
    /// holds no copy of the read order of SPEC §6 — which shows as the tail being caught up for a
    /// stale room without the surface knowing anything about freshness.
    /// </summary>
    [Fact]
    public async Task HistoryToolCatchesTheTailUpThroughTheSharedCore()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddHours(-1));
        world.Fake.Updated = ServerJson.SyncPage(
            updated: [ServerJson.Message("msg-from-the-tail", RoomId, TestWorld.Now.AddSeconds(-40))]);

        await Surface(world).InvokeAsync("get_history", new Dictionary<string, string?>
        {
            ["room"] = RoomId,
            ["limit"] = "50",
        });

        Assert.NotEmpty(world.SyncRequests("UPDATED"));
    }

    /// <summary>
    /// A room the watcher has never seen is a refusal in the core (SPEC §6), and it has to stay a
    /// refusal here: a successful empty answer would read as "nobody wrote there".
    /// </summary>
    [Fact]
    public async Task UnknownRoomComesBackAsAToolErrorAndNotAnEmptySuccess()
    {
        var result = await Surface(new TestWorld()).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = "room-nobody-has-seen", ["limit"] = "50" });

        Assert.True(result.IsError);
    }

    /// <summary>
    /// An id that is neither ours nor quoted is unavailable, and both cases answer 400 (SPEC §7).
    /// The tool says so instead of handing back a message-shaped nothing.
    /// </summary>
    [Fact]
    public async Task UnavailableMessageComesBackAsAToolError()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Fake.Failure = request => request.Path == RocketEndpoints.GetMessage
            ? FakeReply.Error(HttpStatusCode.BadRequest, "error-not-allowed")
            : null;

        var result = await Surface(world).InvokeAsync(
            "resolve_message",
            new Dictionary<string, string?> { ["url_or_id"] = "msg-never-downloaded" });

        Assert.True(result.IsError);
    }

    /// <summary>
    /// A thread whose root is not in the cache is a refusal too (SPEC §11): an empty thread would
    /// read as "the root has no replies".
    /// </summary>
    [Fact]
    public async Task ThreadWithoutARootComesBackAsAToolError()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));

        var result = await Surface(world).InvokeAsync(
            "get_thread",
            new Dictionary<string, string?> { ["tmid"] = "msg-nobody-downloaded" });

        Assert.True(result.IsError);
    }

    /// <summary>
    /// Freshness reaches the MCP answer as data (SPEC §6, §11): staleness must not be invisible
    /// just because the answer skipped the text rendering.
    /// </summary>
    [Fact]
    public async Task ToolResultCarriesTheAsOfOfTheRoomItRead()
    {
        var world = WorldWithThreeCachedMessages();

        var result = await Surface(world).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = RoomId, ["limit"] = "50" });

        Assert.Equal(world.Rooms.Find(RoomId)!.CheckedAt, Assert.Single(result.Rooms!).AsOf);
    }

    /// <summary>
    /// A body cut by <c>message_max_chars</c> is named by its id here as well, so it can be asked
    /// for separately and in full (SPEC §11).
    /// </summary>
    [Fact]
    public async Task ToolResultNamesTheIdsOfTheBodiesItCut()
    {
        var world = WorldWithThreeCachedMessages(new WatcherSettings { MessageMaxChars = 4 });

        var result = await Surface(world).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = RoomId, ["limit"] = "50" });

        Assert.Contains("msg-second", result.TruncatedMessageIds!);
    }

    /// <summary>
    /// And the "how many out of how many" of SPEC §11 travels too — a dropped record and a cut
    /// body are two different facts, and the count is the one that reports the drops.
    /// </summary>
    [Fact]
    public async Task ToolResultSaysHowManyMessagesTheAnswerWouldHaveHeld()
    {
        var world = WorldWithThreeCachedMessages();

        var result = await Surface(world).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = RoomId, ["limit"] = "50" });

        Assert.Equal(3, result.TotalMessages);
    }

    private static McpSurface Surface(TestWorld world) =>
        new(world.Operations, world.Settings);

    private static McpToolDescriptor Tool(McpSurface surface, string name) =>
        surface.Tools.Single(tool => tool.Name == name);

    /// <summary>A fresh room holding three messages, the middle one long enough to be cut.</summary>
    private static TestWorld WorldWithThreeCachedMessages(WatcherSettings? settings = null)
    {
        var world = new TestWorld(settings);
        world.AddRoom(
            RoomId,
            syncedFrom: TestWorld.Now.AddDays(-90),
            checkedAt: TestWorld.Now.AddSeconds(-1));

        world.Messages.Upsert(
            CacheRows.Message("msg-first", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-3), text: "раз"));
        world.Messages.Upsert(
            CacheRows.Message(
                "msg-second",
                roomId: RoomId,
                ts: TestWorld.Now.AddMinutes(-2),
                text: new string('д', 500)));
        world.Messages.Upsert(
            CacheRows.Message("msg-third", roomId: RoomId, ts: TestWorld.Now.AddMinutes(-1), text: "три"));

        return world;
    }
}
