using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9 — the settled gate has <b>two</b> bounds, and this is the third time the same mistake
/// has been made (docs/bugs/11, 16, 18).
///
/// The shape repeats: a rule written for the live case turns out to be true of the whole backlog
/// as well, and the first tick after a pause pays for all of it. Here "quiet for
/// <c>silence_minutes</c>" is true of every conversation that ever happened — a thread that went
/// quiet in January is quiet by any measure. Measured on the first live tick of the fix for bugs
/// 07 and 17: 139 runs queued at once, 103 of them over messages older than August, about $22
/// waiting to be spent.
///
/// The upper bound is the one the arrival path already uses. Too old to interrupt somebody about
/// is too old to pay for.
/// </summary>
public sealed class SettledWindowTests
{
    private const string ThreadRoom = "room-crm-frontend";
    private const string RootId = "msg-root";
    private const string DmRoom = "room-dm-petrov";

    /// <summary>Past <c>silence_minutes</c> (10) and inside <c>notify_max_age_minutes</c> (60).</summary>
    private static readonly TimeSpan JustSettled = TimeSpan.FromMinutes(20);

    /// <summary>Quiet since January, which is quiet by any measure.</summary>
    private static readonly TimeSpan LongOver = TimeSpan.FromDays(240);

    [Fact]
    public async Task AThreadQuietSinceJanuaryQueuesNothing()
    {
        var world = await ThreadAsync(quietFor: LongOver);

        Assert.Empty(world.Agents.EnqueueSettled());
    }

    [Fact]
    public async Task AThreadThatJustWentQuietStillQueues()
    {
        var world = await ThreadAsync(quietFor: JustSettled);

        Assert.Single(world.Agents.EnqueueSettled());
    }

    [Fact]
    public async Task APersonalRoomQuietSinceJanuaryQueuesNothing()
    {
        var world = await PersonalAsync(quietFor: LongOver);

        Assert.Empty(world.Agents.EnqueueSettled());
    }

    [Fact]
    public async Task APersonalRoomThatJustWentQuietStillQueues()
    {
        var world = await PersonalAsync(quietFor: JustSettled);

        Assert.Single(world.Agents.EnqueueSettled());
    }

    /// <summary>
    /// And the bound is the setting, not a number of its own: raising
    /// <c>notify_max_age_minutes</c> brings the old conversation back into scope. Pinned so the
    /// two cannot drift into two different answers to "recent enough to matter".
    /// </summary>
    [Fact]
    public async Task TheUpperBoundIsNotifyMaxAgeMinutes()
    {
        var world = await ThreadAsync(
            quietFor: TimeSpan.FromHours(5),
            settings: new WatcherSettings { NotifyMaxAgeMinutes = 60 * 24 });

        Assert.Single(world.Agents.EnqueueSettled());
    }

    /// <summary>
    /// The live shape, in miniature: a cache full of old conversations and one recent. Exactly
    /// one run, and it is the recent one — not one per conversation the cache has ever held.
    /// </summary>
    [Fact]
    public async Task ABacklogOfOldConversationsCostsOneRunForTheRecentOne()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ThreadRoom, RoomKind.PrivateGroup);

        for (var i = 0; i < 20; i++)
        {
            await SaidAsync(world, Root($"old-root-{i}", TestWorld.Now.AddDays(-200 - i)));
            await SaidAsync(world, Reply($"old-reply-{i}", $"old-root-{i}", TestWorld.Now.AddDays(-200 - i)));
        }

        await SaidAsync(world, Root(RootId, TestWorld.Now.AddMinutes(-25)));
        await SaidAsync(world, Reply("fresh", RootId, TestWorld.Now.AddMinutes(-20)));

        Assert.Equal("fresh", Assert.Single(world.Agents.EnqueueSettled()).SubjectId);
        Assert.Equal(RoomKind.PrivateGroup, room.Kind);
    }

    /// <summary>A followed thread whose last reply landed this long ago.</summary>
    private static async Task<TestWorld> ThreadAsync(TimeSpan quietFor, WatcherSettings? settings = null)
    {
        var world = new TestWorld(settings);
        world.AddRoom(ThreadRoom, RoomKind.PrivateGroup);

        var said = TestWorld.Now - quietFor;
        await SaidAsync(world, Root(RootId, said.AddMinutes(-1)));
        await SaidAsync(world, Reply("reply", RootId, said));

        return world;
    }

    /// <summary>A personal room whose last message landed this long ago.</summary>
    private static async Task<TestWorld> PersonalAsync(TimeSpan quietFor)
    {
        var world = new TestWorld();
        world.AddRoom(DmRoom, RoomKind.Direct);

        var said = TestWorld.Now - quietFor;
        await SaidAsync(world, ServerJson.Message("dm-1", DmRoom, said.AddMinutes(-1)));
        await SaidAsync(world, ServerJson.Message("dm-2", DmRoom, said));

        return world;
    }

    /// <summary>A root carrying the user in <c>replies[]</c> — the participant list of §12.20.</summary>
    private static string Root(string id, DateTimeOffset ts) =>
        ServerJson.Message(id, ThreadRoom, ts, replies: [TestWorld.MyUserId]);

    private static string Reply(string id, string tmid, DateTimeOffset ts) =>
        ServerJson.Message(id, ThreadRoom, ts, tmid: tmid);

    private static async Task SaidAsync(TestWorld world, string json)
    {
        var message = await world.IncomingAsync(json);

        await world.Mentions.UpsertAsync(message, world.Rooms.Find(message.RoomId)!);
    }
}
