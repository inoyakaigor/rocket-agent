using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9, step 7 — a toast and an agent run belong to an <b>insert</b>, not to whatever the
/// delta handed back.
///
/// Measured on the live cache: among 53 agent runs are messages 36 and 63 days old with no
/// <c>editedAt</c> at all — nobody touched their text. They are thread roots with 17 and 6
/// replies, and two more carry reactions. <c>_updatedAt</c> moves when somebody reacts or answers
/// in a thread, so the UPDATED chain hands the old root back as changed and step 7 queued a run
/// on it. Somebody puts a smiley under a July message and we pay to classify it.
///
/// §9 already says this — <c>MentionsMe.UpsertAsync</c> says it in as many words — and the store
/// already knows whether it inserted. It simply never said so.
/// </summary>
public sealed class InsertOnlyRunsTests
{
    private const string RoomId = "room-crm-frontend";

    private const string MessageId = "msg-root";

    /// <summary>A message nobody has seen before is what a run is for.</summary>
    [Fact]
    public async Task AMessageArrivingForTheFirstTimeRaisesARun()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated: [Mentioning(TestWorld.Now)]);

        await world.Watcher.RunAsync();

        Assert.Single(world.Runs.All());
    }

    /// <summary>
    /// The same message a second time raises nothing. This is the reaction and the thread reply:
    /// the row is already there, its text is the same, and the only thing that changed is a
    /// counter on the server.
    /// </summary>
    [Fact]
    public async Task TheSameMessageComingBackRaisesNothing()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated: [Mentioning(TestWorld.Now)]);
        await world.Watcher.RunAsync();

        // Same id, later _updatedAt — exactly what a reaction does to a two-month-old root.
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "p", TestWorld.Now.AddMinutes(5)));
        world.Fake.Updated = ServerJson.SyncPage(
            updated: [Mentioning(TestWorld.Now, updatedAt: TestWorld.Now.AddMinutes(5))]);
        await world.Watcher.RunAsync();

        Assert.Single(world.Runs.All());
    }

    /// <summary>And no second toast either: the two travel together in step 5 and step 7.</summary>
    [Fact]
    public async Task TheSameMessageComingBackRaisesNoSecondToast()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated: [Mentioning(TestWorld.Now)]);
        await world.Watcher.RunAsync();

        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "p", TestWorld.Now.AddMinutes(5)));
        world.Fake.Updated = ServerJson.SyncPage(
            updated: [Mentioning(TestWorld.Now, updatedAt: TestWorld.Now.AddMinutes(5))]);
        await world.Watcher.RunAsync();

        Assert.Single(world.Notifications.Posted);
    }

    /// <summary>
    /// The mark is still recomputed on the way back in. §6 requires it — the delta does not tell
    /// a new message from an edited one, and an edit that added a mention must not leave the row
    /// standing on the answer computed for its previous version. Only the run is withheld.
    /// </summary>
    [Fact]
    public async Task AnEditThatAddsAMentionStillMovesTheMark()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(
            updated: [ServerJson.Message(MessageId, RoomId, TestWorld.Now)]);
        await world.Watcher.RunAsync();

        Assert.Equal(MentionsMeState.None, world.Messages.Find(MessageId)!.MentionsMe);

        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "p", TestWorld.Now.AddMinutes(5)));
        world.Fake.Updated = ServerJson.SyncPage(
            updated: [Mentioning(TestWorld.Now, updatedAt: TestWorld.Now.AddMinutes(5))]);
        await world.Watcher.RunAsync();

        Assert.Equal(MentionsMeState.Personal, world.Messages.Find(MessageId)!.MentionsMe);
        Assert.Empty(world.Runs.All());
    }

    /// <summary>
    /// History dug up by the backwards walk raises nothing either, which was already true and
    /// must stay true: marking up a room as <c>full</c> would otherwise classify a year at once.
    /// </summary>
    [Fact]
    public async Task TheBackwardsWalkStillRaisesNothing()
    {
        var world = Watching(depth: RoomDepth.Full);
        world.Fake.History = (_, _) => ServerJson.HistoryPage(Mentioning(TestWorld.Now.AddDays(-30)));

        await world.Watcher.RunAsync();

        Assert.Empty(world.Runs.All());
    }

    private static TestWorld Watching(RoomDepth depth = RoomDepth.Unset)
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.PrivateGroup, depth: depth);
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.Room(RoomId, "p", TestWorld.Now));
        return world;
    }

    private static string Mentioning(DateTimeOffset ts, DateTimeOffset? updatedAt = null) =>
        ServerJson.Message(
            MessageId,
            RoomId,
            ts,
            updatedAt: updatedAt,
            mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]);
}
