using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9 — a personal room raises one run per <b>conversation</b>, not one per message.
///
/// Measured on the live workspace: a live exchange of twenty replies was twenty runs of
/// <c>claude -p</c>. §9 counts every message of a <c>d</c> room as addressed to the user, which
/// is right for the toast and follows for nothing else — at ~$0.16 and ~15 seconds a run, the
/// conversation had moved three messages on by the time one finished, so its answer was stale
/// before it was shown. The forty rows that accumulated in the queue by 10 September were mostly
/// «спасибо».
///
/// Silence and not a debounce by the clock: a personal chat is a dialogue, and a request cut in
/// half is a request there is nothing to decide about.
/// </summary>
public sealed class DmSilenceTests
{
    private const string RoomId = "room-dm-petrov";

    /// <summary>Ten minutes is the default of <c>dm_silence_minutes</c> (SPEC §3).</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task AnExchangeStillBeingWrittenInQueuesNothing()
    {
        var world = await TalkingAsync(("m1", 0), ("m2", 1), ("m3", 2));

        // Two minutes since the last word: the conversation is not over.
        world.Clock.Advance(TimeSpan.FromMinutes(2));
        world.Agents.EnqueueSettled();

        Assert.Empty(world.Runs.All());
    }

    [Fact]
    public async Task AnExchangeThatWentQuietQueuesOneRun()
    {
        var world = await TalkingAsync(("m1", 0), ("m2", 1), ("m3", 2));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Single(world.Runs.All());
    }

    /// <summary>Twenty replies, one run — the whole point of the change.</summary>
    [Fact]
    public async Task TwentyRepliesAreOneRun()
    {
        var world = await TalkingAsync(
            Enumerable.Range(0, 20).Select(i => ($"m{i}", i)).ToArray());

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Single(world.Runs.All());
    }

    /// <summary>
    /// And the run is over the <b>last</b> message of the exchange. That is what makes the gate
    /// need no bookkeeping: the insert already refuses a second run over the same message.
    /// </summary>
    [Fact]
    public async Task TheRunIsRaisedOverTheLastMessageOfTheExchange()
    {
        var world = await TalkingAsync(("m1", 0), ("m2", 1), ("m3", 2));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Equal("m3", world.Runs.All().Single().SubjectId);
    }

    /// <summary>
    /// A quiet room asked again queues nothing. The watcher walks this every tick — once a
    /// minute — so a second row here would be the per-message arithmetic all over again, only
    /// worse.
    /// </summary>
    [Fact]
    public async Task AskingAgainOverTheSameQuietRoomQueuesNothingNew()
    {
        var world = await TalkingAsync(("m1", 0), ("m2", 1));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();
        world.Clock.Advance(TimeSpan.FromMinutes(30));
        world.Agents.EnqueueSettled();

        Assert.Single(world.Runs.All());
    }

    /// <summary>A second conversation, after the first was answered, is a second run.</summary>
    [Fact]
    public async Task ANewExchangeAfterTheFirstRaisesASecondRun()
    {
        var world = await TalkingAsync(("m1", 0));
        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        await SaidAsync(world, "m2", world.Clock.UtcNow);
        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        world.Agents.EnqueueSettled();

        Assert.Equal(2, world.Runs.All().Count);
    }

    /// <summary>
    /// The conversation handed to the classifier is what the silence delimited — walked back
    /// while each step is no further than <c>dm_silence_minutes</c> from the one after it. So the
    /// gate and the batch cannot disagree about where a conversation ends.
    /// </summary>
    [Fact]
    public async Task TheClassifierIsGivenTheWholeExchangeAndNotOnlyItsLastLine()
    {
        var world = await TalkingAsync(("m1", 0), ("m2", 1), ("m3", 2));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        var run = world.Agents.EnqueueSettled().Single();
        await world.Agents.RunAsync(run);

        var request = world.Agent.Classified.Single();

        Assert.Equal(["m1", "m2"], request.Conversation.Select(message => message.Id));
        Assert.Equal("m3", request.Message.Id);
    }

    /// <summary>
    /// An earlier exchange, separated by a gap wider than the silence, is a different
    /// conversation and stays out of the batch.
    /// </summary>
    [Fact]
    public async Task AnEarlierConversationIsNotPartOfThisOne()
    {
        var world = await TalkingAsync(("old", 0));

        // Well past the silence: whatever comes next is a new exchange.
        world.Clock.Advance(TimeSpan.FromHours(3));
        await SaidAsync(world, "new1", world.Clock.UtcNow);
        await SaidAsync(world, "new2", world.Clock.UtcNow.AddMinutes(1));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(2));
        var run = world.Agents.EnqueueSettled().Single();
        await world.Agents.RunAsync(run);

        Assert.Equal(["new1"], world.Agent.Classified.Single().Conversation.Select(m => m.Id));
    }

    /// <summary>
    /// The executor gets it too, and for a stronger reason: it is the half that acts, and acting
    /// on a line it cannot place is how it answers the wrong question for real.
    /// </summary>
    [Fact]
    public async Task TheExecutorIsGivenTheExchangeAsWell()
    {
        var world = await TalkingAsync(("m1", 0), ("m2", 1));

        world.Clock.Advance(Silence + TimeSpan.FromMinutes(1));
        await world.Agents.RunAsync(world.Agents.EnqueueSettled().Single());

        Assert.Equal(["m1"], world.Agent.Executed.Single().Conversation.Select(m => m.Id));
    }

    /// <summary>
    /// A group room is untouched: there a mention is a message addressed to somebody and stands
    /// on its own, so it queues on arrival and carries no conversation.
    /// </summary>
    [Fact]
    public async Task AGroupRoomStillQueuesOnArrivalAndCarriesNoConversation()
    {
        var world = new TestWorld();
        var room = world.AddRoom("room-group", RoomKind.PrivateGroup);
        var message = await world.IncomingAsync(ServerJson.Message(
            "g1",
            "room-group",
            TestWorld.Now,
            mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]));

        var queued = world.Agents.Enqueue(await world.Mentions.UpsertAsync(message, room))!;
        await world.Agents.RunAsync(queued);

        Assert.Empty(world.Agent.Classified.Single().Conversation);
    }

    /// <summary>A personal room nobody has written in raises nothing.</summary>
    [Fact]
    public void AnEmptyPersonalRoomQueuesNothing()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Direct);

        world.Clock.Advance(TimeSpan.FromDays(1));

        Assert.Empty(world.Agents.EnqueueSettled());
    }

    /// <summary>A personal room with these messages, said at these minute offsets from now.</summary>
    private static async Task<TestWorld> TalkingAsync(params (string Id, int Minute)[] said)
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Direct);

        foreach (var (id, minute) in said)
        {
            await SaidAsync(world, id, TestWorld.Now.AddMinutes(minute));
        }

        // The clock starts where the last message was, so an Advance below is time since it.
        world.Clock.UtcNow = TestWorld.Now.AddMinutes(said[^1].Minute);
        return world;
    }

    private static async Task SaidAsync(TestWorld world, string id, DateTimeOffset ts)
    {
        var room = world.Rooms.Find(RoomId)!;
        var message = await world.IncomingAsync(ServerJson.Message(id, RoomId, ts));

        await world.Mentions.UpsertAsync(message, room);
    }
}
