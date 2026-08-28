using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §7 — the order for a link to a message: the cache by <c>_id</c>, then the quote that
/// cited it, then one <c>chat.getMessage</c>, then an honest refusal. <c>chat.getMessage</c>
/// walks around no access: a room we are not in and a made-up id both answer 400, and only
/// <c>errorType</c> tells them apart — which is why the refusal names both cases and picks
/// neither.
/// </summary>
public sealed class ResolveMessageTests
{
    /// <summary>Where the quote was published — the room we are actually in.</summary>
    private const string QuotingRoomId = "room-crm-frontend";

    /// <summary>Where the link points — a different room, with a different freshness.</summary>
    private const string LinkedRoomId = "room-crm-backend";

    private const string TargetId = "msg-quoted-77";

    [Fact]
    public async Task MessageAlreadyInTheCacheCostsNoRequest()
    {
        var world = new TestWorld();
        world.AddRoom(QuotingRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message(TargetId, roomId: QuotingRoomId, text: "как договорились"));

        await world.Operations.ResolveMessageAsync(TargetId);

        Assert.Empty(world.Handler.Requests);
    }

    [Fact]
    public async Task MessageAlreadyInTheCacheIsReportedAsComingFromTheCache()
    {
        var world = new TestWorld();
        world.AddRoom(QuotingRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message(TargetId, roomId: QuotingRoomId, text: "как договорились"));

        var resolved = await world.Operations.ResolveMessageAsync(TargetId);

        Assert.Equal(ResolvedFrom.Cache, resolved.From);
    }

    /// <summary>
    /// Not in the cache — then the text comes out of the message that quoted it, because that is
    /// exactly what the official client shows and it is data from a room we are in (SPEC §7).
    /// </summary>
    [Fact]
    public async Task MessageMissingFromTheCacheIsTakenOutOfTheQuoteThatCitedIt()
    {
        var world = WorldWithAQuote();

        var resolved = await world.Operations.ResolveMessageAsync(TargetId);

        Assert.Equal("исходное сообщение", resolved.Text);
    }

    [Fact]
    public async Task AuthorOfTheQuotedMessageAlsoComesOutOfTheQuote()
    {
        var world = WorldWithAQuote();

        var resolved = await world.Operations.ResolveMessageAsync(TargetId);

        Assert.Equal("k.orlova", resolved.Author);
    }

    /// <summary>
    /// The quote is in the cache, so answering from it costs nothing — the whole point of not
    /// going to <c>chat.getMessage</c> for a room we cannot read (SPEC §7).
    /// </summary>
    [Fact]
    public async Task AnsweringFromAQuoteCostsNoRequest()
    {
        var world = WorldWithAQuote();

        await world.Operations.ResolveMessageAsync(TargetId);

        Assert.Empty(world.Handler.Requests);
    }

    /// <summary>
    /// The trap of SPEC §11: freshness of an answer built from a quote belongs to the room where
    /// the quote was published. An implementation that reads it off the room the link points at
    /// fails here — the two rooms are checked minutes apart on purpose.
    /// </summary>
    [Fact]
    public async Task FreshnessOfAQuoteAnswerBelongsToTheRoomWhereTheQuoteWasPublished()
    {
        var world = WorldWithAQuote();

        var resolved = await world.Operations.ResolveMessageAsync(TargetId);

        Assert.Equal(world.Rooms.Get(QuotingRoomId).CheckedAt, resolved.Freshness.AsOf);
    }

    /// <summary>The same fact from the other side: it is not the linked room's freshness.</summary>
    [Fact]
    public async Task FreshnessOfAQuoteAnswerIsNotTheOneOfTheRoomTheLinkPointsAt()
    {
        var world = WorldWithAQuote();

        var resolved = await world.Operations.ResolveMessageAsync(TargetId);

        Assert.NotEqual(world.Rooms.Get(LinkedRoomId).CheckedAt, resolved.Freshness.AsOf);
    }

    /// <summary>
    /// Neither cached nor quoted — one <c>chat.getMessage</c>, on the chance that the room is
    /// ours and the message simply has not been downloaded (SPEC §7, step 3).
    /// </summary>
    [Fact]
    public async Task MessageNeitherCachedNorQuotedCostsExactlyOneGetMessage()
    {
        var world = new TestWorld();
        world.AddRoom(LinkedRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Fake.GetMessage = _ => ServerJson.OneMessage(
            ServerJson.Message(TargetId, LinkedRoomId, TestWorld.Now.AddMinutes(-9)));

        await world.Operations.ResolveMessageAsync(TargetId);

        Assert.Single(world.Handler.To(RocketEndpoints.GetMessage));
    }

    /// <summary>
    /// 400 is the answer both to a room we have no access to and to an id that never existed
    /// (SPEC §7, §12.11).
    /// </summary>
    [Fact]
    public async Task GetMessageAnsweringFourHundredTurnsIntoAnHonestRefusal()
    {
        var world = WorldWhereGetMessageRefuses();

        await Assert.ThrowsAsync<MessageUnavailableException>(
            () => world.Operations.ResolveMessageAsync(TargetId));
    }

    /// <summary>
    /// And the refusal does not guess which of the two it was — the <c>errorType</c> that only
    /// the server saw does not leak into it (SPEC §7, step 4).
    /// </summary>
    [Fact]
    public async Task TheRefusalDoesNotGuessWhichOfTheTwoCasesItWas()
    {
        var world = WorldWhereGetMessageRefuses();

        var refusal = await Assert.ThrowsAsync<MessageUnavailableException>(
            () => world.Operations.ResolveMessageAsync(TargetId));

        Assert.DoesNotContain("not-allowed", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The link points into <see cref="LinkedRoomId"/>, the quote sits in
    /// <see cref="QuotingRoomId"/>, and the two rooms were checked at different moments — so a
    /// freshness taken from the wrong one cannot pass by accident.
    /// </summary>
    private static TestWorld WorldWithAQuote()
    {
        var world = new TestWorld();
        world.AddRoom(QuotingRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.AddRoom(LinkedRoomId, checkedAt: TestWorld.Now.AddHours(-5));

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
                quotedRoomName: LinkedRoomId,
                quotedTs: TestWorld.Now.AddHours(-9))));

        return world;
    }

    private static TestWorld WorldWhereGetMessageRefuses()
    {
        var world = new TestWorld();
        world.AddRoom(LinkedRoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Fake.Failure = request => request.Path == RocketEndpoints.GetMessage
            ? FakeReply.Error(System.Net.HttpStatusCode.BadRequest, "error-not-allowed")
            : null;

        return world;
    }
}
