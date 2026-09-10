using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9 — a thread the user follows raises one run per <b>discussion</b>, not one per reply.
///
/// Measured on the live cache: 48 of 94 runs were raised by replies inside threads of group
/// rooms, 38 of them in threads the user is a participant of. One discussion produced fourteen
/// runs, another ten, a third eight; twelve of those 38 messages are under twenty characters —
/// «спасибо», «уже вижу», «положи его)». About $6 for acknowledgements.
///
/// The marking is not at fault: following a thread is a legitimate ground of §12.20, read off the
/// root's <c>replies[]</c>. Per-reply runs simply never followed from it — this is bug 07 with the
/// conversation delimited by a thread instead of a room, so the same gate applies.
/// </summary>
public sealed class ThreadSilenceTests
{
    private const string RoomId = "room-crm-frontend";
    private const string RootId = "msg-root";

    private static readonly TimeSpan Silence = TimeSpan.FromMinutes(10);

    /// <summary>A discussion still going gets no run, however many replies it has.</summary>
    [Fact]
    public async Task ADiscussionStillGoingQueuesNothing()
    {
        var world = await ThreadAsync(("r1", 1), ("r2", 2), ("r3", 3));

        world.Clock.Advance(TimeSpan.FromMinutes(2));
        world.Agents.EnqueueSettled();

        Assert.Empty(world.Runs.All());
    }

    /// <summary>Fourteen replies, one run — the number that came out of the live cache.</summary>
    [Fact]
    public async Task FourteenRepliesAreOneRun()
    {
        var world = await ThreadAsync(
            Enumerable.Range(1, 14).Select(i => ($"r{i}", i)).ToArray());

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Single(world.Runs.All());
    }

    [Fact]
    public async Task TheRunIsRaisedOverTheLastReply()
    {
        var world = await ThreadAsync(("r1", 1), ("r2", 2), ("r3", 3));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Equal("r3", world.Runs.All().Single().SubjectId);
    }

    /// <summary>
    /// A reply does not queue when it arrives, even in a group room where an ordinary mention
    /// does. This is the arrival half of the change, and without it the gate would only ever add
    /// a run to the ones already raised.
    /// </summary>
    [Fact]
    public async Task AReplyDoesNotQueueOnArrival()
    {
        var world = Watching();
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.Room(RoomId, "p", TestWorld.Now));
        world.Fake.Updated = ServerJson.SyncPage(updated: [Root(), Reply("r1", 1)]);

        await world.Watcher.RunAsync();

        Assert.Empty(world.Runs.All());
    }

    /// <summary>
    /// A mention outside any thread still queues on arrival: there a message naming the user
    /// stands on its own, and waiting on silence would only delay it (SPEC §9).
    /// </summary>
    [Fact]
    public async Task AMentionOutsideAThreadStillQueuesOnArrival()
    {
        var world = Watching();
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.Room(RoomId, "p", TestWorld.Now));
        world.Fake.Updated = ServerJson.SyncPage(updated: [
            ServerJson.Message(
                "plain",
                RoomId,
                TestWorld.Now,
                mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]),
        ]);

        await world.Watcher.RunAsync();

        Assert.Single(world.Runs.All());
    }

    /// <summary>
    /// Both steps of §10 get the discussion, and the <b>root</b> is in it. Without the root a
    /// batch of «можешь глянуть?» explains nothing — the root is what the replies are about.
    /// </summary>
    [Fact]
    public async Task TheClassifierIsGivenTheThreadIncludingItsRoot()
    {
        var world = await ThreadAsync(("r1", 1), ("r2", 2), ("r3", 3));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        await world.Agents.RunAsync(world.Agents.EnqueueSettled().Single());

        var request = world.Agent.Classified.Single();

        Assert.Equal([RootId, "r1", "r2"], request.Conversation.Select(m => m.Id));
        Assert.Equal("r3", request.Message.Id);
    }

    [Fact]
    public async Task TheExecutorIsGivenTheThreadAsWell()
    {
        var world = await ThreadAsync(("r1", 1), ("r2", 2));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        await world.Agents.RunAsync(world.Agents.EnqueueSettled().Single());

        Assert.Equal([RootId, "r1"], world.Agent.Executed.Single().Conversation.Select(m => m.Id));
    }

    /// <summary>
    /// A thread the user has answered in himself raises nothing: his own messages are never
    /// <c>Personal</c> (SPEC §9), so the thread's newest message is not one, and the gate looks at
    /// the newest rather than the newest-personal precisely so this case drops out on its own.
    /// </summary>
    [Fact]
    public async Task AThreadTheUserAnsweredInHimselfQueuesNothing()
    {
        var world = await ThreadAsync(("r1", 1), ("r2", 2));
        await SaidAsync(world, ServerJson.Message(
            "mine",
            RoomId,
            TestWorld.Now.AddMinutes(3),
            author: "i.zviagintsev",
            authorId: TestWorld.MyUserId,
            tmid: RootId));

        world.Clock.UtcNow = TestWorld.Now.AddMinutes(3);
        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Empty(world.Runs.All());
    }

    /// <summary>Asked again over the same quiet thread, nothing new — the tick walks this every minute.</summary>
    [Fact]
    public async Task AskingAgainOverTheSameQuietThreadQueuesNothingNew()
    {
        var world = await ThreadAsync(("r1", 1));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();
        world.Clock.Advance(TimeSpan.FromHours(1));
        world.Agents.EnqueueSettled();

        Assert.Single(world.Runs.All());
    }

    /// <summary>A reply after the run was raised is a new turn of the discussion, so a new run.</summary>
    [Fact]
    public async Task AReplyAfterTheRunRaisesASecondRun()
    {
        var world = await ThreadAsync(("r1", 1));
        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        await SaidAsync(world, Reply("r2", 40));
        world.Clock.UtcNow = TestWorld.Now.AddMinutes(40);
        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Equal(2, world.Runs.All().Count);
    }

    /// <summary>
    /// A thread inside a personal chat is one conversation and not two: the room gate leaves
    /// threaded messages to the thread gate, so the same discussion is never queued twice.
    /// </summary>
    [Fact]
    public async Task AThreadInsideAPersonalChatIsQueuedOnce()
    {
        var world = new TestWorld();
        world.AddRoom("room-dm", RoomKind.Direct);
        await SaidAsync(world, ServerJson.Message("dm-root", "room-dm", TestWorld.Now));
        await SaidAsync(world, ServerJson.Message(
            "dm-reply",
            "room-dm",
            TestWorld.Now.AddMinutes(1),
            tmid: "dm-root"));

        world.Clock.UtcNow = TestWorld.Now.AddMinutes(1) + Silence + TimeSpan.FromMinutes(1);

        Assert.Single(world.Agents.EnqueueSettled());
    }

    private static TestWorld Watching()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.PrivateGroup);
        return world;
    }

    /// <summary>A followed thread with these replies, at these minute offsets from the root.</summary>
    private static async Task<TestWorld> ThreadAsync(params (string Id, int Minute)[] replies)
    {
        var world = Watching();
        await SaidAsync(world, Root());

        foreach (var (id, minute) in replies)
        {
            await SaidAsync(world, Reply(id, minute));
        }

        world.Clock.UtcNow = TestWorld.Now.AddMinutes(replies[^1].Minute);
        return world;
    }

    /// <summary>
    /// The root, carrying the user in <c>replies[]</c> — the participant list Rocket.Chat keeps,
    /// which is what «a thread he takes part in» is read off (SPEC §12.20).
    /// </summary>
    private static string Root() =>
        ServerJson.Message(RootId, RoomId, TestWorld.Now, replies: [TestWorld.MyUserId]);

    private static string Reply(string id, int minute) =>
        ServerJson.Message(id, RoomId, TestWorld.Now.AddMinutes(minute), tmid: RootId);

    private static async Task SaidAsync(TestWorld world, string json)
    {
        var message = await world.IncomingAsync(json);

        await world.Mentions.UpsertAsync(message, world.Rooms.Find(message.RoomId)!);
    }
}
