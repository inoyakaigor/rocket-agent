using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10, the second reason a run exists — the summary. Once per <c>digest_hours</c> per room
/// with <c>attention='digest'</c> that saw new messages, one run over the whole batch.
///
/// One run per <b>room</b> and not per message is the load-bearing part: a single machine channel
/// would otherwise cost tens of thousands of LLM calls a day, which is the arithmetic §10 spells
/// out. And <c>mentions</c> and <c>ignore</c> get no summary at all — there only what is
/// addressed to the user matters, and "what went on in general" is not wanted even in a digest.
/// </summary>
public sealed class DigestRunTests
{
    private const string DigestRoom = "room-infra-alerts-p2";

    private const string MentionsRoom = "room-env-staging";

    private const string IgnoreRoom = "room-ci-status";

    [Fact]
    public async Task ARoomWatchedForDigestsWithNewMessagesGetsARun()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);

        var runs = await world.Agents.RunDigestsAsync();

        Assert.Single(runs);
    }

    /// <summary>
    /// SPEC §10: <c>ENV_*</c>, CI status chats and the rest of the machine traffic are watched
    /// for mentions only. A summary of them is the very volume the second axis exists to refuse.
    /// </summary>
    [Fact]
    public async Task ARoomWatchedOnlyForMentionsGetsNoDigestRun()
    {
        var world = WorldWith(RoomAttention.Mentions, messages: 3);

        var runs = await world.Agents.RunDigestsAsync();

        Assert.Empty(runs);
    }

    [Fact]
    public async Task AnIgnoredRoomGetsNoDigestRun()
    {
        var world = WorldWith(RoomAttention.Ignore, messages: 3);

        var runs = await world.Agents.RunDigestsAsync();

        Assert.Empty(runs);
    }

    /// <summary>
    /// The arithmetic of SPEC §10 itself: three messages are one call, not three.
    /// </summary>
    [Fact]
    public async Task ThreeMessagesOfOneRoomCostOneRunAndNotThree()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);

        await world.Agents.RunDigestsAsync();

        Assert.Single(world.Runs.All());
    }

    [Fact]
    public async Task TheClassifierIsCalledOnceForTheWholeRoom()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);

        await world.Agents.RunDigestsAsync();

        Assert.Single(world.Agent.Digested);
    }

    [Fact]
    public async Task TheBatchCarriesEveryMessageTheRoomAccumulated()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);

        await world.Agents.RunDigestsAsync();

        Assert.Equal(3, world.Agent.Digested.Single().Messages.Count);
    }

    /// <summary>
    /// The row has no room of its own (SPEC §4 keeps <c>agent_runs</c> at the columns it needs),
    /// so a run that covers a room names the room where a personal run names its message —
    /// otherwise the period check below would have nothing to key off.
    /// </summary>
    [Fact]
    public async Task ADigestRunNamesTheRoomItCoversRatherThanOneOfItsMessages()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);

        var run = (await world.Agents.RunDigestsAsync()).Single();

        Assert.Equal(DigestRoom, run.SubjectId);
    }

    /// <summary>
    /// SPEC §10: once per <c>digest_hours</c>. A second pass inside the period is what a watcher
    /// polling every minute would do, and it must add nothing.
    /// </summary>
    [Fact]
    public async Task ASecondPassInsideThePeriodRaisesNoSecondRunForTheSameRoom()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);
        await world.Agents.RunDigestsAsync();

        world.Clock.Advance(TimeSpan.FromHours(world.Settings.DigestHours - 1));
        await world.Agents.RunDigestsAsync();

        Assert.Single(world.Runs.All());
    }

    [Fact]
    public async Task ThePeriodElapsedTheRoomGetsItsNextRun()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);
        await world.Agents.RunDigestsAsync();

        world.Clock.Advance(TimeSpan.FromHours(world.Settings.DigestHours + 1));
        world.Messages.Upsert(CacheRows.Message(
            "msg-after-the-period",
            roomId: DigestRoom,
            ts: world.Clock.UtcNow.AddMinutes(-5),
            text: "новое после периода"));

        await world.Agents.RunDigestsAsync();

        Assert.Equal(2, world.Runs.All().Count);
    }

    /// <summary>
    /// SPEC §10: the summary is raised by new messages, not by the clock alone. A quiet room
    /// would otherwise pay for a report saying nothing happened, once a day, forever.
    /// </summary>
    [Fact]
    public async Task ARoomWithNoNewMessagesInThePeriodGetsNoRun()
    {
        var world = new TestWorld();
        world.AddRoom(DigestRoom, attention: RoomAttention.Digest);
        world.Messages.Upsert(CacheRows.Message(
            "msg-last-week",
            roomId: DigestRoom,
            ts: TestWorld.Now.AddDays(-7),
            text: "давно и не в этом периоде"));

        var runs = await world.Agents.RunDigestsAsync();

        Assert.Empty(runs);
    }

    /// <summary>
    /// SPEC §9, §10: <c>@all</c> and <c>@here</c> raise no run of their own — that is settled in
    /// <see cref="ClassificationQueueTests"/> — but they are not thereby lost. The state exists
    /// so the announcement lands in its room's summary instead of costing a run per channel.
    /// </summary>
    [Fact]
    public async Task AnAnnouncementToEveryoneEntersTheDigestOfItsRoom()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 0);
        world.Messages.Upsert(CacheRows.Message(
            "msg-to-everyone",
            roomId: DigestRoom,
            ts: TestWorld.Now.AddMinutes(-10),
            text: "@here завтра в 10 разбор инцидента",
            mentionsMe: MentionsMeState.Everyone));

        await world.Agents.RunDigestsAsync();

        Assert.Contains(
            world.Agent.Digested.Single().Messages,
            message => message.Id == "msg-to-everyone");
    }

    /// <summary>An announcement is not itself a reason to skip the summary either.</summary>
    [Fact]
    public async Task ARoomWhoseOnlyNewMessageIsAnAnnouncementStillGetsItsDigest()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 0);
        world.Messages.Upsert(CacheRows.Message(
            "msg-to-everyone",
            roomId: DigestRoom,
            ts: TestWorld.Now.AddMinutes(-10),
            text: "@all релиз в пятницу",
            mentionsMe: MentionsMeState.Everyone));

        var runs = await world.Agents.RunDigestsAsync();

        Assert.Single(runs);
    }

    /// <summary>The batch is the room's own: a summary mixing rooms would name neither.</summary>
    [Fact]
    public async Task MessagesOfAnotherRoomStayOutOfThisRoomsBatch()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);
        world.AddRoom(MentionsRoom, attention: RoomAttention.Mentions);
        world.Messages.Upsert(CacheRows.Message(
            "msg-elsewhere",
            roomId: MentionsRoom,
            ts: TestWorld.Now.AddMinutes(-2),
            text: "чужая комната"));

        await world.Agents.RunDigestsAsync();

        Assert.All(
            world.Agent.Digested.Single().Messages,
            message => Assert.Equal(DigestRoom, message.RoomId));
    }

    /// <summary>Two digest rooms are two runs — one each, never one shared report.</summary>
    [Fact]
    public async Task TwoDigestRoomsGetOneRunEach()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);
        world.AddRoom("room-team-chat", attention: RoomAttention.Digest);
        world.Messages.Upsert(CacheRows.Message(
            "msg-team-1",
            roomId: "room-team-chat",
            ts: TestWorld.Now.AddMinutes(-6),
            text: "обсуждение"));

        var runs = await world.Agents.RunDigestsAsync();

        Assert.Equal(2, runs.Count);
    }

    /// <summary>
    /// The whole batch goes through step 1 (SPEC §10) — the classifier's own explanation is the
    /// report a digest run leaves, and SPEC §11 makes that report the digest itself.
    /// </summary>
    [Fact]
    public async Task TheDigestRunCarriesTheClassifiersExplanationAsItsReport()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);
        world.Agent.DigestVerdict = new ClassifierVerdict
        {
            Category = "digest",
            Reason = "за сутки: два алерта по диску и один откат",
        };

        var run = (await world.Agents.RunDigestsAsync()).Single();

        Assert.Equal("за сутки: два алерта по диску и один откат", run.Report);
    }

    /// <summary>A finished summary is not left hanging in <c>running</c> (SPEC §4, §10).</summary>
    [Fact]
    public async Task AFinishedDigestRunIsClosedRatherThanLeftRunning()
    {
        var world = WorldWith(RoomAttention.Digest, messages: 3);

        var run = (await world.Agents.RunDigestsAsync()).Single();

        Assert.Equal(RunStatus.Done, run.Status);
    }

    /// <summary>
    /// One room, one <c>attention</c>, and the messages it accumulated over the last hours.
    /// </summary>
    private static TestWorld WorldWith(RoomAttention attention, int messages)
    {
        var world = new TestWorld();
        world.AddRoom(RoomIdOf(attention), attention: attention);

        for (var index = 0; index < messages; index++)
        {
            world.Messages.Upsert(CacheRows.Message(
                $"msg-digest-{index}",
                roomId: RoomIdOf(attention),
                ts: TestWorld.Now.AddMinutes(-30 + index),
                text: $"строка {index}"));
        }

        return world;
    }

    private static string RoomIdOf(RoomAttention attention) => attention switch
    {
        RoomAttention.Digest => DigestRoom,
        RoomAttention.Mentions => MentionsRoom,
        _ => IgnoreRoom,
    };
}
