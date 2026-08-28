using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §6 — the read path is cache first, then a freshness check. The window is a
/// deduplication window and not a cache policy: a burst of parallel tool calls in one agent
/// turn must not become five identical requests, and everything wider than that is deliberate
/// blindness for exactly that many seconds.
/// </summary>
public sealed class ReadFreshnessTests
{
    private const string RoomId = "room-crm-frontend";

    /// <summary>
    /// Inside the window the answer is the cache, and the count that proves it is zero
    /// requests — not "one request fewer" (SPEC §6, step 2).
    /// </summary>
    [Fact]
    public async Task ReadInsideTheDeduplicationWindowMakesNoRequestsAtAll()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("msg-cached", roomId: RoomId));

        await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Empty(world.Handler.Requests);
    }

    /// <summary>Outside the window the tail is caught up first (SPEC §6, step 3).</summary>
    [Fact]
    public async Task ReadOutsideTheWindowCatchesTheTailUp()
    {
        var world = StaleRoomWithFreshTail();

        await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.NotEmpty(world.SyncRequests("UPDATED"));
    }

    /// <summary>
    /// And the answer is handed over after that catch-up, not before it: what the delta brought
    /// in is already in the transcript (SPEC §6, steps 3 and 4).
    /// </summary>
    [Fact]
    public async Task AnswerOutsideTheWindowAlreadyCarriesWhatTheTailBroughtIn()
    {
        var world = StaleRoomWithFreshTail();

        var transcript = await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Contains("msg-from-the-tail", transcript.Messages.Select(m => m.Id));
    }

    /// <summary>
    /// The ban on an ignored room lives at policy level, so one question from the agent does not
    /// walk around it — the answer comes from cache with no request behind it (SPEC §6).
    /// </summary>
    [Fact]
    public async Task IgnoredRoomIsAnsweredFromCacheWithoutASingleRequest()
    {
        var world = new TestWorld();
        world.AddRoom(
            RoomId,
            attention: RoomAttention.Ignore,
            checkedAt: TestWorld.Now.AddHours(-1));
        world.Messages.Upsert(CacheRows.Message("msg-cached", roomId: RoomId));

        await world.Operations.GetHistoryAsync(RoomId, limit: 50);

        Assert.Empty(world.Handler.Requests);
    }

    /// <summary>
    /// A room absent from <c>rooms</c> does not exist for reading: the reader may not call
    /// <c>rooms.get</c>, so it can neither create the room nor initialise its watermarks. The
    /// honest answer is a refusal, and an empty transcript would read as "nobody wrote there"
    /// (SPEC §6).
    /// </summary>
    [Fact]
    public async Task UnknownRoomIsRefusedInsteadOfAnsweredWithAnEmptyTranscript()
    {
        var world = new TestWorld();

        await Assert.ThrowsAsync<UnknownRoomException>(
            () => world.Operations.GetHistoryAsync("room-nobody-has-seen", limit: 50));
    }

    /// <summary>A room last checked an hour ago, with one message waiting in the delta.</summary>
    private static TestWorld StaleRoomWithFreshTail()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddHours(-1));
        world.Fake.Updated = ServerJson.SyncPage(
            updated: [ServerJson.Message("msg-from-the-tail", RoomId, TestWorld.Now.AddSeconds(-40))]);

        return world;
    }
}
