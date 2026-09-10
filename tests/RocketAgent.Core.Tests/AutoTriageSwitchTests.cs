using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3, §9 — <c>experimental_auto_triage</c>, the one switch over the watcher's own
/// initiative.
///
/// A group room throughout, not a personal one: SPEC §9 holds a personal room back until it
/// goes quiet, and a test written on one would be measuring that gate instead of this switch.
///
/// Everything that spends money without a human present sits behind it. What does not: toasts,
/// which cost nothing and are what a person expects of a messenger, and the queue itself — a row
/// is <c>pending</c> because somebody put it there, and <c>retry_run</c> is a person asking for a
/// run rather than the watcher deciding on one.
/// </summary>
public sealed class AutoTriageSwitchTests
{
    private const string RoomId = "room-crm-frontend";

    private const string MessageId = "msg-personal";

    [Fact]
    public async Task WithTheSwitchOffTheTickQueuesNothing()
    {
        var world = await TickedAsync(autoTriage: false);

        Assert.Empty(world.Runs.All());
    }

    /// <summary>
    /// And the message is still remembered, still marked, still announced. The switch decides
    /// what the client starts on its own, never what it reads or says (SPEC §6, §9).
    /// </summary>
    [Fact]
    public async Task WithTheSwitchOffTheToastStillGoesUp()
    {
        var world = await TickedAsync(autoTriage: false);

        Assert.Single(world.Notifications.Posted);
    }

    [Fact]
    public async Task WithTheSwitchOffTheMessageIsStillMarked()
    {
        var world = await TickedAsync(autoTriage: false);

        Assert.Equal(MentionsMeState.Personal, world.Messages.Find(MessageId)!.MentionsMe);
    }

    [Fact]
    public async Task WithTheSwitchOnTheTickQueuesAsBefore()
    {
        var world = await TickedAsync(autoTriage: true);

        Assert.Single(world.Runs.All());
    }

    /// <summary>
    /// A run that is already <c>pending</c> runs whatever the switch says — that is what makes
    /// <c>retry_run</c> work on an installed Release binary with auto-triage off (SPEC §11).
    /// </summary>
    [Fact]
    public async Task AQueuedRunIsStillExecutedWithTheSwitchOff()
    {
        var world = World(autoTriage: false);
        var room = world.AddRoom(RoomId, RoomKind.PrivateGroup);
        var message = await world.IncomingAsync(Mentioning(TestWorld.Now));

        var queued = world.Agents.Enqueue(await world.Mentions.UpsertAsync(message, room))!;
        var ran = await world.Agents.RunAsync(queued);

        Assert.Equal(RunStatus.Done, ran.Status);
    }

    /// <summary>
    /// The default follows the build, which is what was asked for: a Debug binary is the one
    /// being worked on, a Release binary the one installed and left running. The test states the
    /// rule rather than the value, so it holds in both configurations instead of failing in
    /// whichever one it was not written in.
    /// </summary>
    [Fact]
    public void TheDefaultFollowsTheBuild()
    {
#if DEBUG
        Assert.True(new WatcherSettings().ExperimentalAutoTriage);
#else
        Assert.False(new WatcherSettings().ExperimentalAutoTriage);
#endif
    }

    private static async Task<TestWorld> TickedAsync(bool autoTriage)
    {
        var world = World(autoTriage);
        world.AddRoom(RoomId, RoomKind.PrivateGroup);
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.Room(RoomId, "p", TestWorld.Now));
        world.Fake.Updated = ServerJson.SyncPage(updated: [Mentioning(TestWorld.Now)]);

        await world.Watcher.RunAsync();
        return world;
    }

    private static TestWorld World(bool autoTriage) =>
        new(new WatcherSettings { ExperimentalAutoTriage = autoTriage });

    private static string Mentioning(DateTimeOffset ts) =>
        ServerJson.Message(
            MessageId,
            RoomId,
            ts,
            mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]);
}
