using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10, step 1 — one call of <c>[agent] classifier</c> per message, and what it is given:
/// the message with its author and its mark, the room, the thread root when there is one, and
/// the categories with their descriptions. Anything missing from that list is a decision the
/// classifier has to make without the grounds the spec promised it.
/// </summary>
public sealed class ClassifierStepTests
{
    private const string RoomId = "room-dm-petrov";
    private const string SubjectId = "msg-to-classify";
    private const string RootId = "msg-thread-root";

    [Fact]
    public async Task TheClassifierIsCalledOnceForOneMessage()
    {
        var world = new TestWorld();

        await ClassifiedAsync(world);

        Assert.Single(world.Agent.Classified);
    }

    /// <summary>
    /// SPEC §3, §10: the command comes off <c>[agent] classifier</c> and is not built here.
    /// </summary>
    [Fact]
    public async Task TheClassifierRunsTheCommandFromTheAgentSection()
    {
        var world = new TestWorld();

        var request = await ClassifiedAsync(world);

        Assert.Equal(world.AgentSettings.Classifier, request.Command);
    }

    /// <summary>
    /// The cached row itself, so the text, the author and the <c>mentions_me</c> mark travel
    /// together and none of the three can drift from what the cache holds.
    /// </summary>
    [Fact]
    public async Task TheClassifierIsGivenTheMessageRowItMustClassify()
    {
        var world = new TestWorld();
        var message = await QueuedAsync(world);

        var request = await ClassifiedAsync(world, message);

        Assert.Equal(message, request.Message);
    }

    [Fact]
    public async Task TheClassifierIsGivenTheRoomTheMessageCameFrom()
    {
        var world = new TestWorld();

        var request = await ClassifiedAsync(world);

        Assert.Equal(RoomId, request.Room.Id);
    }

    /// <summary>
    /// A reply carries the root of its thread, without which the classifier reads one line out
    /// of a conversation it cannot see (SPEC §10).
    /// </summary>
    [Fact]
    public async Task TheClassifierIsGivenTheThreadRootWhenThereIsOne()
    {
        var world = new TestWorld();
        await world.CacheAsync(ServerJson.Message(RootId, RoomId, TestWorld.Now.AddHours(-1)));
        var reply = await QueuedAsync(world, tmid: RootId);

        var request = await ClassifiedAsync(world, reply);

        Assert.Equal(RootId, request.ThreadRoot?.Id);
    }

    [Fact]
    public async Task TheClassifierIsGivenNoThreadRootForAMessageOutsideAThread()
    {
        var world = new TestWorld();

        var request = await ClassifiedAsync(world);

        Assert.Null(request.ThreadRoot);
    }

    /// <summary>
    /// The whole list, name plus <c>description</c> (SPEC §10) — the description is the only
    /// thing that tells the categories apart, so a list of bare names is not the same input.
    /// </summary>
    [Fact]
    public async Task TheClassifierIsGivenEveryCategoryWithItsDescription()
    {
        var world = new TestWorld();

        var request = await ClassifiedAsync(world);

        Assert.Equal(world.AgentSettings.Categories, request.Categories);
    }

    /// <summary>Queues a personal message — a room of kind <c>d</c> needs no mention (SPEC §9).</summary>
    private static async Task<CachedMessage> QueuedAsync(TestWorld world, string? tmid = null)
    {
        var room = world.Rooms.Find(RoomId) ?? world.AddRoom(RoomId, RoomKind.Direct);
        var message = await world.IncomingAsync(ServerJson.Message(
            SubjectId,
            RoomId,
            TestWorld.Now.AddMinutes(-1),
            text: "подними стенд crm-frontend, пожалуйста",
            tmid: tmid));

        return await world.Mentions.UpsertAsync(message, room);
    }

    private static async Task<ClassifierRequest> ClassifiedAsync(TestWorld world, CachedMessage? message = null)
    {
        var queued = world.Agents.Enqueue(message ?? await QueuedAsync(world))!;
        await world.Agents.RunAsync(queued);

        return world.Agent.Classified.Single();
    }
}
