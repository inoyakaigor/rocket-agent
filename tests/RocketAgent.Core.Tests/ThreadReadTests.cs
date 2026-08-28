using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11, the eighth operation — <c>get_thread(tmid)</c>. It is a read of a thread and
/// therefore a read of the room its root sits in: the same cache-first order of SPEC §6, the
/// same freshness window, the same <c>as_of</c>, <c>source</c> and coverage bounds on the way
/// back out.
/// </summary>
public sealed class ThreadReadTests
{
    private const string RoomId = "room-crm-frontend";

    private const string RootId = "msg-thread-root";

    private static readonly DateTimeOffset RootTs = TestWorld.Now.AddMinutes(-30);

    /// <summary>The thread is its root plus the answers to it, and the root is one of them.</summary>
    [Fact]
    public async Task ThreadCarriesItsRootAndNotOnlyTheAnswersToIt()
    {
        var world = FreshThread();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.Contains(RootId, thread.Messages.Select(message => message.Id));
    }

    /// <summary>And the answers, which is the half the operation exists for.</summary>
    [Fact]
    public async Task ThreadCarriesTheRepliesOfItsRoot()
    {
        var world = FreshThread();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.Contains("msg-reply-1", thread.Messages.Select(message => message.Id));
    }

    /// <summary>
    /// A message of the same room that belongs to no thread is not part of this one. Otherwise
    /// <c>get_thread</c> would be <c>get_history</c> with extra steps.
    /// </summary>
    [Fact]
    public async Task ThreadLeavesOutRoomMessagesThatAreNotItsReplies()
    {
        var world = FreshThread();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.DoesNotContain("msg-outside-the-thread", thread.Messages.Select(message => message.Id));
    }

    /// <summary>
    /// The room is derived from the root — the caller names a <c>tmid</c> and nothing else
    /// (SPEC §11), so the answer has to say which room it came out of itself.
    /// </summary>
    [Fact]
    public async Task ThreadReportsTheRoomItsRootBelongsTo()
    {
        var world = FreshThread();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.Equal(RoomId, thread.RoomId);
    }

    /// <summary>
    /// Inside the deduplication window the answer is the cache, and the count that proves it is
    /// zero requests — the same window as a read of the room (SPEC §6, step 2).
    /// </summary>
    [Fact]
    public async Task ThreadInsideTheFreshnessWindowMakesNoRequestsAtAll()
    {
        var world = FreshThread();

        await world.Operations.GetThreadAsync(RootId);

        Assert.Empty(world.Handler.Requests);
    }

    /// <summary>Outside the window the tail of that room is caught up first (SPEC §6, step 3).</summary>
    [Fact]
    public async Task ThreadOutsideTheWindowCatchesTheTailUpFirst()
    {
        var world = StaleThreadWithFreshTail();

        await world.Operations.GetThreadAsync(RootId);

        Assert.NotEmpty(world.SyncRequests("UPDATED"));
    }

    /// <summary>
    /// And the answer is handed over after the catch-up: a reply the delta brought in is already
    /// in the thread (SPEC §6, steps 3 and 4).
    /// </summary>
    [Fact]
    public async Task ThreadOutsideTheWindowAlreadyCarriesTheReplyTheTailBroughtIn()
    {
        var world = StaleThreadWithFreshTail();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.Contains("msg-reply-from-the-tail", thread.Messages.Select(message => message.Id));
    }

    /// <summary>
    /// An ignored room is not caught up here either: the ban is policy and not a watcher detail,
    /// so asking for a thread instead of a room must not walk around it (SPEC §6).
    /// </summary>
    [Fact]
    public async Task ThreadInAnIgnoredRoomIsAnsweredFromCacheWithoutASingleRequest()
    {
        var world = FreshThread(attention: RoomAttention.Ignore, checkedAt: TestWorld.Now.AddHours(-1));

        await world.Operations.GetThreadAsync(RootId);

        Assert.Empty(world.Handler.Requests);
    }

    /// <summary>
    /// With no root in the cache there is no room to derive, no freshness to check and no tail to
    /// catch up. The honest answer is a refusal: an empty transcript would read as "the thread
    /// has no replies" (SPEC §6, §11).
    /// </summary>
    [Fact]
    public async Task ThreadWithoutARootInTheCacheIsRefusedInsteadOfAnsweredEmpty()
    {
        var world = FreshThread();

        await Assert.ThrowsAsync<UnknownThreadRootException>(
            () => world.Operations.GetThreadAsync("msg-nobody-downloaded"));
    }

    /// <summary>
    /// <c>as_of</c> of the room the root belongs to — one value per answer, because this
    /// operation touches exactly one room (SPEC §11).
    /// </summary>
    [Fact]
    public async Task ThreadCarriesTheAsOfOfTheRoomItWasReadFrom()
    {
        var world = FreshThread();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.Equal(world.Rooms.Find(RoomId)!.CheckedAt, thread.AsOf);
    }

    /// <summary><c>source</c> — cache, since nothing was asked of the server (SPEC §6).</summary>
    [Fact]
    public async Task ThreadAnsweredFromTheCacheSaysSoInItsSource()
    {
        var world = FreshThread();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.Equal(TranscriptSource.Cache, thread.Source);
    }

    /// <summary>
    /// The lower bound of guaranteed coverage travels along, so an uncovered range cannot be
    /// invisible to whoever decides on this data (SPEC §6, §11).
    /// </summary>
    [Fact]
    public async Task ThreadCarriesTheLowerCoverageBoundOfItsRoom()
    {
        var world = FreshThread();

        var thread = await world.Operations.GetThreadAsync(RootId);

        Assert.Equal(world.Rooms.Find(RoomId)!.SyncedFrom, thread.CoverageFrom);
    }

    /// <summary>A thread root, one reply, and one message of the same room outside the thread.</summary>
    private static TestWorld FreshThread(
        RoomAttention attention = RoomAttention.Mentions,
        DateTimeOffset? checkedAt = null)
    {
        var world = new TestWorld();
        world.AddRoom(
            RoomId,
            attention: attention,
            syncedFrom: TestWorld.Now.AddDays(-90),
            checkedAt: checkedAt ?? TestWorld.Now.AddSeconds(-1));

        world.Messages.Upsert(CacheRows.Message(RootId, roomId: RoomId, ts: RootTs));
        world.Messages.Upsert(
            CacheRows.Message("msg-reply-1", roomId: RoomId, ts: RootTs.AddMinutes(1), tmid: RootId));
        world.Messages.Upsert(
            CacheRows.Message("msg-outside-the-thread", roomId: RoomId, ts: RootTs.AddMinutes(2)));

        return world;
    }

    /// <summary>The same thread in a room last checked an hour ago, with a reply in the delta.</summary>
    private static TestWorld StaleThreadWithFreshTail()
    {
        var world = FreshThread(checkedAt: TestWorld.Now.AddHours(-1));
        world.Fake.Updated = ServerJson.SyncPage(
            updated:
            [
                ServerJson.Message(
                    "msg-reply-from-the-tail",
                    RoomId,
                    TestWorld.Now.AddSeconds(-40),
                    tmid: RootId),
            ]);

        return world;
    }
}
