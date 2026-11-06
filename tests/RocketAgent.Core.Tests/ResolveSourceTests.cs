using System.Text.Json;
using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/43 — both surfaces of SPEC §11 say which step of §7 answered
/// <c>resolve_message</c>, because that is what tells the room on the answer apart from the room
/// the link points at. On an answer out of a quote they are different rooms on purpose, and an
/// answer that does not say so reads as a message already downloaded.
///
/// The live session read it exactly that way: it called <c>get_thread</c> on the id, was told
/// the root is not in the cache, and concluded the room could not be read at all — while one
/// <c>get_history</c> would have opened it from the server (docs/bugs/13).
/// </summary>
public sealed class ResolveSourceTests
{
    /// <summary>Where the quote was published — the room we are actually in.</summary>
    private const string QuotingRoomId = "room-crm-frontend";

    /// <summary>Where the link points — a room the cache has never seen.</summary>
    private const string LinkedRoomName = "room-crm-backend";

    private const string TargetId = "msg-quoted-77";

    [Fact]
    public async Task McpAnswerOutOfAQuoteSaysItCameFromAQuote()
    {
        var result = await Resolve(WorldWithAQuote());

        Assert.Equal(ResolvedFrom.Quote, result.From);
    }

    /// <summary>
    /// And it travels as the word the enumeration is spelled with, like every other enumeration
    /// of the answer (SPEC §4, §11) — a number here would say nothing to the agent reading it.
    /// </summary>
    [Fact]
    public async Task TheStepTravelsAsAWord()
    {
        var json = JsonSerializer.Serialize(await Resolve(WorldWithAQuote()), McpJson.Options);

        Assert.Contains("\"From\":\"quote\"", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// The other side of the same fact: a hit in the cache says so, so the two are told apart by
    /// the answer rather than guessed at.
    /// </summary>
    [Fact]
    public async Task McpAnswerOutOfTheCacheSaysItCameFromTheCache()
    {
        var world = new TestWorld();
        world.AddRoom(QuotingRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message(TargetId, roomId: QuotingRoomId, text: "как договорились"));

        var result = await Resolve(world);

        Assert.Equal(ResolvedFrom.Cache, result.From);
    }

    /// <summary>Every other operation leaves the field out: it is a fact about this one.</summary>
    [Fact]
    public async Task AnswerOfAnotherOperationCarriesNoStep()
    {
        var world = WorldWithAQuote();

        var result = await new McpSurface(world.Operations, world.Settings).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = QuotingRoomId });

        Assert.Null(result.From);
    }

    /// <summary>
    /// The CLI says it too, above the transcript. The two surfaces share no renderer, so a mark
    /// added to one alone is the drift of bugs 20, 24, 27 and 37.
    /// </summary>
    [Fact]
    public async Task CliPrintsTheStepAboveTheTranscript()
    {
        var world = WorldWithAQuote();

        var result = await new CliSurface(world.Operations, world.Settings)
            .RunAsync(["resolve_message", "--url_or_id", TargetId]);

        Assert.StartsWith("# ответ из цитаты", result.Stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the refusal of <c>get_thread</c> names the way out. It is the whole of what the
    /// caller gets, and without it the live session took it for "this room cannot be read".
    /// </summary>
    [Fact]
    public async Task RefusalOfAThreadWithNoCachedRootNamesTheWayOut()
    {
        var world = new TestWorld();
        world.AddRoom(QuotingRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));

        var refusal = await Assert.ThrowsAsync<UnknownThreadRootException>(
            () => world.Operations.GetThreadAsync(TargetId));

        Assert.Contains("get_history", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// docs/bugs/44 — the operation <c>TruncatedMessageIds</c> sends the caller to hands the
    /// message over in full. Cut by <c>message_max_chars</c>, a body over that ceiling could not
    /// be read whole by anything at all: the client named the id and then refused to give it.
    /// </summary>
    [Fact]
    public async Task AMessageOverMessageMaxCharsIsResolvedInFull()
    {
        var world = WorldWithALongMessage(length: 4496);

        var result = await Resolve(world);

        Assert.Equal(4496, result.Messages!.Single().Text!.Length);
    }

    /// <summary>And it is not named as cut, because it was not.</summary>
    [Fact]
    public async Task AMessageHandedOverInFullIsNotNamedAsCut()
    {
        var world = WorldWithALongMessage(length: 4496);

        var result = await Resolve(world);

        Assert.Empty(result.TruncatedMessageIds!);
    }

    /// <summary>
    /// The ceiling is still there, one step up: the text comes off somebody else's server and
    /// nothing on the row bounds its length. Measured on the live cache, 115910 messages: the
    /// longest is 5898 characters and none reaches output_max_chars — the bound is a boundary
    /// rather than an instrument.
    /// </summary>
    [Fact]
    public async Task AMessageOverOutputMaxCharsIsStillCut()
    {
        var world = WorldWithALongMessage(length: 25_000);

        var result = await Resolve(world);

        Assert.StartsWith(
            new string('т', world.Settings.OutputMaxChars),
            result.Messages!.Single().Text,
            StringComparison.Ordinal);

        Assert.Equal(TargetId, Assert.Single(result.TruncatedMessageIds!));
    }

    /// <summary>
    /// And the transcript still cuts by <c>message_max_chars</c>: there the records are many,
    /// and one long body does crowd the others out (SPEC §11).
    /// </summary>
    [Fact]
    public async Task TheTranscriptStillCutsByMessageMaxChars()
    {
        var world = WorldWithALongMessage(length: 4496);

        var result = await new McpSurface(world.Operations, world.Settings).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = QuotingRoomId });

        Assert.Equal(TargetId, Assert.Single(result.TruncatedMessageIds!));
    }

    /// <summary>
    /// The CLI hands it over in full as well, and does not drop the one record it was called
    /// for while fitting the answer to <c>output_max_chars</c> (docs/bugs/44).
    /// </summary>
    [Fact]
    public async Task CliPrintsAMessageOverMessageMaxCharsInFull()
    {
        var world = WorldWithALongMessage(length: 4496);

        var result = await new CliSurface(world.Operations, world.Settings)
            .RunAsync(["resolve_message", "--url_or_id", TargetId]);

        Assert.Contains(new string('т', 4496), result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(OutputFormat.BodyCutMark, result.Stdout, StringComparison.Ordinal);
    }

    /// <summary>A room holding one message of that length, and nothing else.</summary>
    private static TestWorld WorldWithALongMessage(int length)
    {
        var world = new TestWorld();
        world.AddRoom(QuotingRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message(
            TargetId,
            roomId: QuotingRoomId,
            ts: TestWorld.Now.AddMinutes(-3),
            text: new string('т', length)));

        return world;
    }

    private static Task<McpToolResult> Resolve(TestWorld world) =>
        new McpSurface(world.Operations, world.Settings).InvokeAsync(
            "resolve_message",
            new Dictionary<string, string?> { ["url_or_id"] = TargetId });

    /// <summary>
    /// The message itself is not in the cache; the message that quoted it is, in another room.
    /// </summary>
    private static TestWorld WorldWithAQuote()
    {
        var world = new TestWorld();
        world.AddRoom(QuotingRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));

        world.Messages.Upsert(CacheRows.Message(
            "msg-quoting",
            roomId: QuotingRoomId,
            ts: TestWorld.Now.AddMinutes(-3),
            text: "смотри выше",
            raw: ServerJson.QuotingMessage(
                "msg-quoting",
                QuotingRoomId,
                TestWorld.Now.AddMinutes(-3),
                quotedId: TargetId,
                quotedRoomName: LinkedRoomName,
                quotedTs: TestWorld.Now.AddHours(-9))));

        return world;
    }
}
