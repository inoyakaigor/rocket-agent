using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9, step 4 — "concerns me" is decided by structural fields and by nothing else. The
/// four grounds of <c>Personal</c> are the kind of the room, an entry in <c>mentions[]</c> for
/// the user, an entry for one of his teams, and a thread he takes part in. The text is never
/// read for this: that is the agent's job (§9), and a message saying <c>@CRM</c> without the
/// matching entry proves the difference (§12.20).
///
/// The mark is three states and not a flag: <c>@all</c> and <c>@here</c> concern the user
/// (<c>Everyone</c>) without being addressed to him, and only <c>Personal</c> raises a toast and
/// enters the classification queue (§9, steps 5–7).
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class MentionsMeTests
{
    private const string ChannelId = "room-env-staging";
    private const string DirectId = "room-dm-petrov";
    private const string MessageId = "msg-mention";
    private const string SomebodyElse = "usr-petrov-14";

    /// <summary>
    /// The measured ids of team <c>CRM</c> (SPEC §12.21). They differ in the last character
    /// alone, and only the first one ever appears in <c>mentions[]._id</c>.
    /// </summary>
    private const string CrmTeamId = "66fd290720e97bbc2a5fba39";

    private const string CrmTeamRoomId = "66fd290720e97bbc2a5fba3f";

    /// <summary>A team the user is not a member of.</summary>
    private const string ForeignTeamId = "66fd290720e97bbc2a5fba11";

    [Fact]
    public async Task MentionEntryWithTheUsersIdSetsTheMark()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]));

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));
    }

    [Fact]
    public async Task MentionEntryWithSomebodyElsesIdLeavesTheMarkOff()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.PersonMention(SomebodyElse, "a.petrov")]));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// A team is told apart from a human by <c>type='team'</c> and its <c>_id</c> is matched
    /// against the user's own teams (SPEC §9, §12.20, §12.21).
    /// </summary>
    [Fact]
    public async Task TeamMentionOfOneOfTheUsersOwnTeamsSetsTheMark()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        world.Fake.TeamsList = ServerJson.TeamsList(ServerJson.Team(CrmTeamId, CrmTeamRoomId, "CRM"));
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.TeamMention(CrmTeamId, "CRM")]));

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));
    }

    [Fact]
    public async Task TeamMentionOfATeamTheUserIsNotInLeavesTheMarkOff()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        world.Fake.TeamsList = ServerJson.TeamsList(ServerJson.Team(CrmTeamId, CrmTeamRoomId, "CRM"));
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.TeamMention(ForeignTeamId, "PM")]));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// The trap of SPEC §12.21. What arrives in <c>mentions[]._id</c> is the team's <c>_id</c>,
    /// and the team's <c>roomId</c> differs from it in the last character alone
    /// (<c>…5fba39</c> against <c>…5fba3f</c>). A comparison by prefix, or one that truncates the
    /// value, accepts both and stays green while being wrong; only a character-by-character
    /// comparison over the whole length rejects this mention.
    /// </summary>
    [Fact]
    public async Task TeamMentionCarryingTheTeamsRoomIdLeavesTheMarkOff()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        world.Fake.TeamsList = ServerJson.TeamsList(ServerJson.Team(CrmTeamId, CrmTeamRoomId, "CRM"));
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.TeamMention(CrmTeamRoomId, "CRM")]));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// In a room of kind <c>d</c> every message concerns the user, so an empty
    /// <c>mentions[]</c> changes nothing (SPEC §9).
    /// </summary>
    [Fact]
    public async Task AnyMessageInADirectRoomSetsTheMarkWithoutAnyMentionEntry()
    {
        var world = new TestWorld();
        var room = world.AddRoom(DirectId, RoomKind.Direct);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            DirectId,
            TestWorld.Now.AddMinutes(-1)));

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// "My thread" is read off the root's <c>replies[]</c> — the participant list — and not off
    /// the author of the root (SPEC §9, §12.20).
    /// </summary>
    [Fact]
    public async Task ThreadReplyWhoseRootListsTheUserInRepliesSetsTheMark()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        await world.CacheAsync(ServerJson.Message(
            "msg-root",
            ChannelId,
            TestWorld.Now.AddHours(-3),
            replies: [TestWorld.MyUserId, SomebodyElse]));

        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            tmid: "msg-root"));

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));
    }

    [Fact]
    public async Task ThreadReplyWhoseRootDoesNotListTheUserLeavesTheMarkOff()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        await world.CacheAsync(ServerJson.Message(
            "msg-root",
            ChannelId,
            TestWorld.Now.AddHours(-3),
            replies: [SomebodyElse]));

        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            tmid: "msg-root"));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// A root that is not in the cache leaves the mark off: there is nowhere to learn whether
    /// the user takes part in that thread, and guessing is not allowed (SPEC §9).
    /// </summary>
    [Fact]
    public async Task ThreadReplyWithNoCachedRootLeavesTheMarkOff()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            tmid: "msg-root-not-cached"));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// The direct check that the decision is not taken on the text (SPEC §9): the message reads
    /// <c>@CRM</c>, the user is in team <c>CRM</c>, and <c>mentions[]</c> is empty — so the mark
    /// stays off. The live message of §12.20 carried the entry; a message without it is a
    /// message about a team, not to it.
    /// </summary>
    [Fact]
    public async Task TextNamingTheTeamWithoutAMentionEntryLeavesTheMarkOff()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        world.Fake.TeamsList = ServerJson.TeamsList(ServerJson.Team(CrmTeamId, CrmTeamRoomId, "CRM"));
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            text: "@CRM у нас упал стенд, посмотрите"));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// The mark is recomputed on every upsert (SPEC §6): the delta does not tell a new message
    /// from an edited one, so a row written when the message had no mention must not keep that
    /// answer once the edit added one. Only the recomputation is asserted here — the toast and
    /// the agent run belong to an insert, not to an edit (SPEC §9), and to a later tranche.
    /// </summary>
    [Fact]
    public async Task EditThatAddedAMentionRecomputesTheMarkOnUpsert()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var ts = TestWorld.Now.AddMinutes(-20);

        var first = await world.IncomingAsync(ServerJson.Message(MessageId, ChannelId, ts));
        await world.Mentions.UpsertAsync(first, room);

        var edited = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            ts,
            updatedAt: TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]));
        await world.Mentions.UpsertAsync(edited, room);

        Assert.Equal(MentionsMeState.Personal, world.Messages.Find(MessageId)!.MentionsMe);
    }

    /// <summary>
    /// SPEC §9: <c>@all</c> counts, but as its own state. It is an entry in <c>mentions[]</c>
    /// shaped like a human one, so the only thing that tells it apart is the <c>_id</c> — and
    /// an implementation that compares that <c>_id</c> against the user's leaves the mark off
    /// entirely, which is the mistake this asserts against.
    /// </summary>
    [Fact]
    public async Task AllMentionSetsTheEveryoneState()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.EveryoneMention("all")]));

        Assert.Equal(MentionsMeState.Everyone, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// <c>@here</c> is the same state as <c>@all</c> (SPEC §9): both are addressed to the
    /// channel, and nothing downstream asks which of the two words was used.
    /// </summary>
    [Fact]
    public async Task HereMentionSetsTheEveryoneState()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.EveryoneMention("here")]));

        Assert.Equal(MentionsMeState.Everyone, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// Personal beats everyone (SPEC §9): a message that names the user and the channel at once
    /// is <c>Personal</c>, because it is the personal address that decides what happens with the
    /// message in steps 5–7 and the broader ground cannot take that away.
    /// </summary>
    [Fact]
    public async Task PersonalMentionAlongsideAnAllStaysPersonal()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.EveryoneMention("all"), ServerJson.PersonMention(TestWorld.MyUserId)]));

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// The same priority on the ground that is weighed last — the thread (SPEC §9). An
    /// implementation that answers <c>Everyone</c> as soon as it sees the <c>@all</c> entry
    /// passes the test above and fails this one, and a reply in the user's own thread is exactly
    /// the message that must not be demoted to a digest.
    /// </summary>
    [Fact]
    public async Task ThreadReplyCarryingAnAllStaysPersonal()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        await world.CacheAsync(ServerJson.Message(
            "msg-root",
            ChannelId,
            TestWorld.Now.AddHours(-3),
            replies: [TestWorld.MyUserId, SomebodyElse]));

        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            tmid: "msg-root",
            mentions: [ServerJson.EveryoneMention("all")]));

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// SPEC §9: the user's own message never counts, and an <c>@all</c> of his own is no
    /// exception — an announcement he has just posted himself is the last thing he needs a
    /// digest about.
    /// </summary>
    [Fact]
    public async Task AllInTheUsersOwnMessageLeavesTheStateOff()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.EveryoneMention("all")],
            authorId: TestWorld.MyUserId));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// An <c>@all</c> is not a team entry, so it must not buy a <c>teams.list</c> request
    /// (SPEC §5, §9): the list is read only for a message that actually carries a
    /// <c>type='team'</c> entry, and an announcement in every channel would otherwise put the
    /// price of a tick where §6 does not count it.
    /// </summary>
    [Fact]
    public async Task AllMentionCostsNoTeamsListRequest()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.EveryoneMention("all")]));

        await world.Mentions.StateAsync(message, room);

        Assert.Empty(world.Handler.To(RocketEndpoints.TeamsList));
    }

    /// <summary>
    /// The third state goes into the column the schema already has (SPEC §4, §9): the same
    /// <c>mentions_me INTEGER</c>, holding <c>2</c>. Read through a connection of its own, the
    /// way the other process sees the file — a value that only round-trips through our own
    /// mapping would prove nothing about what is stored.
    /// </summary>
    [Fact]
    public void EveryoneStateIsStoredAsTwoInTheSameColumn()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Messages.Upsert(CacheRows.Message(MessageId, mentionsMe: MentionsMeState.Everyone));

        Assert.Equal(
            "2",
            temp.Scalar($"SELECT mentions_me FROM messages WHERE id = '{MessageId}'"));
    }

    /// <summary>And it comes back as the state it was written as, not as "not zero".</summary>
    [Fact]
    public void EveryoneStateComesBackFromTheCacheAsEveryone()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Messages.Upsert(CacheRows.Message(MessageId, mentionsMe: MentionsMeState.Everyone));

        Assert.Equal(MentionsMeState.Everyone, cache.Messages.Find(MessageId)!.MentionsMe);
    }

    /// <summary>
    /// The state reaches the row through the upsert, which is the only place any write path puts
    /// it (SPEC §6, §9) — computing it correctly and writing something else would leave the
    /// digest with nothing to work from.
    /// </summary>
    [Fact]
    public async Task UpsertWritesTheEveryoneState()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            MessageId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.EveryoneMention("all")]));

        await world.Mentions.UpsertAsync(message, room);

        Assert.Equal(MentionsMeState.Everyone, world.Messages.Find(MessageId)!.MentionsMe);
    }
}
