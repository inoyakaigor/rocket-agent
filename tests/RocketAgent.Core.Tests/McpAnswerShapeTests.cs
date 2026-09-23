using System.Text.Json;
using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — what the MCP surface puts on the wire. The answer travels as structures, but the
/// structures carry the data of the eight operations and nothing besides: the verbatim server
/// response of §4 stays in the cache, every enumeration goes out in the spelling the filters
/// take back, and <c>output_max_chars</c> is measured on the JSON the agent receives rather
/// than on a rendering nobody on this surface ever sees.
/// </summary>
public sealed class McpAnswerShapeTests
{
    private const string RoomId = "room-crm-frontend";

    /// <summary>
    /// A token that exists only inside the verbatim server response, so finding it in the answer
    /// means the whole of <c>raw</c> travelled with it.
    /// </summary>
    private const string RawOnlyToken = "PARAGRAPH";

    /// <summary>
    /// <c>raw</c> is the server's whole response including the markdown parse tree, and §4 keeps
    /// it because <c>mentions[]</c> and <c>replies[]</c> have no column of their own. That is
    /// ours to read; none of the eight operations of §11 needs it. Measured live: one day of one
    /// room, 58 messages — 42712 of the 67779 characters of the answer were this field alone,
    /// eleven times the message text it was shipped beside.
    /// </summary>
    [Fact]
    public async Task RawDoesNotTravelToTheAgent()
    {
        var json = Json(await History(WorldWith(3)));

        Assert.DoesNotContain(RawOnlyToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Raw\"", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// And it stays on the row while it stays out of the answer: the <c>mentions_me</c> mark of
    /// §9 is computed off <c>raw</c>, and the attachments of §8 are read out of it too.
    /// </summary>
    [Fact]
    public async Task RawStaysOnTheRowTheAnswerIsBuiltFrom()
    {
        var result = await History(WorldWith(3));

        Assert.Contains(RawOnlyToken, result.Messages![^1].Raw, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every enumeration of the answer goes out as the word its column stores (SPEC §4), because
    /// the agent filters the next call by the value it read in this one. An integer breaks that
    /// circle: <c>depth</c> read back as <c>2</c> and passed back as <c>2</c> is refused.
    /// </summary>
    [Fact]
    public void EveryEnumerationTravelsAsTheWordItIsStoredAs()
    {
        List<(object Value, string Word)> spellings =
        [
            .. Enum.GetValues<RoomKind>().Select(kind => ((object)kind, RoomKinds.ToRaw(kind))),
            .. Enum.GetValues<RoomDepth>().Select(depth => ((object)depth, RoomDepths.ToRaw(depth))),
            .. Enum.GetValues<RoomAttention>().Select(mark => ((object)mark, RoomAttentions.ToRaw(mark))),
            .. Enum.GetValues<RunStatus>().Select(status => ((object)status, RunStatuses.ToRaw(status))),
            .. Enum.GetValues<CategoryMode>().Select(mode => ((object)mode, CategoryModes.ToRaw(mode))),
        ];

        Assert.Equal(
            spellings.Select(spelling => $"\"{spelling.Word}\""),
            spellings.Select(spelling => JsonSerializer.Serialize(spelling.Value, McpJson.Options)));
    }

    /// <summary>
    /// The two enumerations that have no map of their own arrive as words as well — the CLI
    /// renders both this way, and a number here would be the same broken circle as above.
    /// </summary>
    [Fact]
    public async Task SourceAndMentionsMeTravelAsWordsToo()
    {
        var json = Json(await History(WorldWith(3, MentionsMeState.Personal)));

        Assert.Contains("\"Source\":\"cache\"", json, StringComparison.Ordinal);
        Assert.Contains("\"MentionsMe\":\"personal\"", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the three marks of a room line, in the spelling <c>list_rooms</c> takes back as its
    /// own filters (SPEC §11).
    /// </summary>
    [Fact]
    public async Task ListRoomsSpellsItsMarksTheWayItsFiltersReadThem()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.PrivateGroup, RoomDepth.Full, RoomAttention.Digest);

        var json = Json(await Surface(world).InvokeAsync("list_rooms", NoArguments));

        Assert.Contains("\"Kind\":\"p\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Depth\":\"full\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Attention\":\"digest\"", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §11: the ceiling is on one answer of the client, and on this surface the answer is
    /// the JSON. It was measured against a transcript nobody here receives, so it never fired —
    /// a day of one room went out whole at more than three times <c>output_max_chars</c>.
    /// </summary>
    [Fact]
    public async Task AnAnswerOverTheCeilingIsCutToFitIt()
    {
        var world = WorldWith(60);

        var result = await History(world);

        Assert.True(
            McpJson.Length(result) <= world.Settings.OutputMaxChars,
            $"the answer is {McpJson.Length(result)} characters");
    }

    /// <summary>
    /// Cut the way the transcript cuts: whole records off the old edge, and the count says how
    /// many are shown out of how many (SPEC §11) — a dropped record and a cut body are two
    /// different facts.
    /// </summary>
    [Fact]
    public async Task TheCutDropsWholeRecordsFromTheOldEdgeAndSaysSo()
    {
        var result = await History(WorldWith(60));

        Assert.Equal(60, result.TotalMessages);
        Assert.True(result.ShownMessages < result.TotalMessages, "nothing was dropped");
        Assert.Equal(result.ShownMessages, result.Messages!.Count);

        // The newest record survives, and the oldest is the one that went.
        Assert.Equal("msg-59", result.Messages[^1].Id);
        Assert.DoesNotContain("msg-00", result.Messages.Select(message => message.Id));
    }

    /// <summary>
    /// A record dropped by the ceiling is not named among the cut bodies: it was not cut, it is
    /// simply absent, and offering to ask for it in full would mislead (SPEC §11).
    /// </summary>
    [Fact]
    public async Task ARecordDroppedByTheCeilingIsNotNamedAsACutBody()
    {
        var result = await History(WorldWith(60, settings: new WatcherSettings { MessageMaxChars = 8 }));

        Assert.Empty(result.TruncatedMessageIds!.Except(
            result.Messages!.Select(message => message.Id),
            StringComparer.Ordinal));
    }

    /// <summary>
    /// An answer that fits is handed over whole — the ceiling is a safeguard and not a format,
    /// so an ordinary read must not lose a record to it.
    /// </summary>
    [Fact]
    public async Task AnAnswerUnderTheCeilingKeepsEveryRecord()
    {
        var result = await History(WorldWith(3));

        Assert.Equal(3, result.ShownMessages);
        Assert.Equal(3, result.TotalMessages);
    }

    /// <summary>
    /// A field the operation does not answer with is absent rather than empty. Nine of them rode
    /// on every answer, of which one or two are ever relevant — noise in every call, and on a
    /// <c>get_file</c> answer more of the answer than the path it was asked for.
    /// </summary>
    [Fact]
    public async Task AFieldTheOperationDoesNotAnswerWithIsAbsent()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);

        var json = Json(await Surface(world).InvokeAsync("list_rooms", NoArguments));

        Assert.Contains("\"RoomList\"", json, StringComparison.Ordinal);

        foreach (var absent in new[] { "RunList", "Messages", "Rooms", "ShownMessages", "TotalMessages", "FilePath", "Line", "TruncatedMessageIds" })
        {
            Assert.DoesNotContain($"\"{absent}\"", json, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// But a list the operation <b>does</b> answer with arrives even when it is empty: an absent
    /// <c>RunList</c> and an empty one would read the same, and "the watcher did nothing" is a
    /// fact the agent has to be able to see (SPEC §11).
    /// </summary>
    [Fact]
    public async Task AnEmptyAnswerOfAnOperationStillArrivesAsAnEmptyList()
    {
        var json = Json(await Surface(new TestWorld()).InvokeAsync("list_runs", NoArguments));

        Assert.Contains("\"RunList\":[]", json, StringComparison.Ordinal);
    }

    private static readonly IReadOnlyDictionary<string, string?> NoArguments =
        new Dictionary<string, string?>();

    /// <summary>
    /// docs/bugs/20 — reactions reach the agent, and this is the surface that matters: the two
    /// shapes of §11 share no renderer, so a field added to the transcript alone was visible on
    /// the CLI and absent from every MCP answer. The live session asked about ✅ twice and was
    /// told twice that the cache does not give them out.
    /// </summary>
    [Fact]
    public async Task ReactionsTravelToTheAgent()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message(
            "m-1",
            roomId: RoomId,
            text: "готово",
            raw: """{"_id":"m-1","reactions":{":white_check_mark:":{"usernames":["o.popov"]}}}"""));

        var result = await History(world);

        Assert.Equal("✅ o.popov", result.Messages!.Single().Reactions);
        Assert.Contains("✅ o.popov", Json(result), StringComparison.Ordinal);
    }

    /// <summary>
    /// A row built with no server response behind it — the one resolve_message makes out of a
    /// quote (SPEC §7) — has nothing to read, and must not turn into a parse error on the way
    /// out.
    /// </summary>
    [Fact]
    public void AMessageWithNoServerResponseHasNoReactions()
    {
        Assert.Null(MessageReactions.Of(string.Empty));
    }

    /// <summary>
    /// docs/bugs/24 — what a message forwards reaches the agent too, not only the CLI. The two
    /// surfaces share no renderer, so a field added to the transcript alone would leave the
    /// caller this client exists for reading an empty link.
    /// </summary>
    [Fact]
    public async Task AForwardedMessageTravelsWithWhatItForwards()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message(
            "m-1",
            roomId: RoomId,
            text: "[ ](https://workzone.chat/group/room?msg=old99)",
            raw: """
                {"_id":"m-1","attachments":[{"message_link":"https://workzone.chat/group/room?msg=old99",
                 "author_name":"a.butsina","ts":"2026-09-23T09:12:25.142Z","text":"@PM Всем привет!"}]}
                """));

        var result = await History(world);

        Assert.Equal(
            "> a.butsina, 2026-09-23T09:12:25.142Z: @PM Всем привет!",
            result.Messages!.Single().Quote);
        Assert.Contains("@PM Всем привет!", Json(result), StringComparison.Ordinal);
    }

    private static McpSurface Surface(TestWorld world) => new(world.Operations, world.Settings);

    private static string Json(McpToolResult result) =>
        JsonSerializer.Serialize(result, McpJson.Options);

    private static Task<McpToolResult> History(TestWorld world) =>
        Surface(world).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = RoomId });

    /// <summary>
    /// A fresh room holding that many messages, each with a body the size of a real one and a
    /// <c>raw</c> holding the markdown parse tree the live server sends.
    /// </summary>
    private static TestWorld WorldWith(
        int messages,
        MentionsMeState mentionsMe = MentionsMeState.None,
        WatcherSettings? settings = null)
    {
        var world = new TestWorld(settings);
        world.AddRoom(
            RoomId,
            syncedFrom: TestWorld.Now.AddDays(-90),
            checkedAt: TestWorld.Now.AddSeconds(-1));

        for (var number = 0; number < messages; number++)
        {
            var id = $"msg-{number:00}";

            world.Messages.Upsert(CacheRows.Message(
                id,
                roomId: RoomId,
                ts: TestWorld.Now.AddMinutes(number - messages),
                text: new string('т', 400),
                raw: $$"""{"_id":"{{id}}","md":[{"type":"{{RawOnlyToken}}","value":"{{new string('т', 400)}}"}]}""",
                mentionsMe: mentionsMe));
        }

        return world;
    }
}
