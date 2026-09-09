using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9, steps 5 and 7 — how old a message may be and still be worth waking somebody about.
///
/// Two measurements, both from the live cache, and they turn out to be one problem.
///
/// Of 53 agent runs, forty-nine started inside one thirty-second window: the first tick after the
/// watcher came up, catching its tail up from a watermark hours old and classifying the backlog
/// in one burst. Twenty-six were older than a day. The user had read all of it by then.
///
/// And among them are messages 36 and 63 days old with no <c>editedAt</c> — thread roots with 17
/// and 6 replies, and two more carrying reactions. <c>_updatedAt</c> moves when somebody reacts
/// or answers in a thread, so the UPDATED chain hands an old root back; and because those rooms
/// are <c>depth=unset</c> and were never walked, it was the root's <b>first</b> arrival in the
/// cache. So "only on insert" would not have stopped it — the age is what tells them apart.
/// </summary>
public sealed class StaleMessageTests
{
    private const string RoomId = "room-crm-frontend";

    [Fact]
    public async Task AFreshMentionStillRaisesEverything()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated: [Mentioning(TestWorld.Now.AddMinutes(-2))]);

        await world.Watcher.RunAsync();

        Assert.Single(world.Runs.All());
        Assert.Single(world.Notifications.Posted);
    }

    /// <summary>
    /// A message older than the window raises neither. Nobody wants to be told at six about
    /// something they read at noon, and nobody wants to pay to classify it.
    /// </summary>
    [Fact]
    public async Task AStaleMentionRaisesNeitherToastNorRun()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated: [Mentioning(TestWorld.Now.AddHours(-3))]);

        await world.Watcher.RunAsync();

        Assert.Empty(world.Runs.All());
        Assert.Empty(world.Notifications.Posted);
    }

    /// <summary>
    /// The July thread root, arriving because somebody reacted to it. This is the measured case,
    /// and it is a first insert — so age is the only thing that can catch it.
    /// </summary>
    [Fact]
    public async Task AnOldRootPulledBackByAReactionRaisesNothing()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            Mentioning(TestWorld.Now.AddDays(-63), updatedAt: TestWorld.Now),
        ]);

        await world.Watcher.RunAsync();

        Assert.Empty(world.Runs.All());
    }

    /// <summary>
    /// But it is still written to the cache, with its mark. The window decides what to wake
    /// somebody about, never what to remember — the archive is the point of the client (SPEC §6).
    /// </summary>
    [Fact]
    public async Task AStaleMessageIsStillCachedAndStillMarked()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated: [Mentioning(TestWorld.Now.AddHours(-3))]);

        await world.Watcher.RunAsync();

        var cached = world.Messages.Find("msg-1");
        Assert.NotNull(cached);
        Assert.Equal(MentionsMeState.Personal, cached.MentionsMe);
    }

    /// <summary>
    /// The window is a setting, because how long "just now" lasts is a property of the person
    /// and not of the protocol. At the shipped hour, five of the measured fifty-three runs would
    /// have survived.
    /// </summary>
    [Fact]
    public async Task TheWindowIsTakenFromTheSettings()
    {
        var world = Watching(new WatcherSettings { NotifyMaxAgeMinutes = 60 * 24 * 90 });
        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            Mentioning(TestWorld.Now.AddDays(-63), updatedAt: TestWorld.Now),
        ]);

        await world.Watcher.RunAsync();

        Assert.Single(world.Runs.All());
    }

    private static TestWorld Watching(WatcherSettings? settings = null)
    {
        var world = new TestWorld(settings);
        world.AddRoom(RoomId, RoomKind.PrivateGroup);
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.Room(RoomId, "p", TestWorld.Now));
        return world;
    }

    private static string Mentioning(DateTimeOffset ts, DateTimeOffset? updatedAt = null) =>
        ServerJson.Message(
            "msg-1",
            RoomId,
            ts,
            updatedAt: updatedAt,
            mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]);
}
