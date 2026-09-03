using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9, step 5 — «тост на каждое новое „касается меня“ — сразу, не дожидаясь агента», and
/// the text rule of SPEC §2: the toast names the room and the gist, and the token is in neither.
///
/// The three states of the mark decide it and nothing else: state <c>1</c> raises a toast,
/// <c>2</c> belongs to the room's summary and <c>0</c> to nobody. If <c>@all</c> raised a toast,
/// every announcement in every channel would be one — exactly the noise the states exist for.
///
/// Nothing here reaches a screen: the toast is posted to <see cref="RecordingNotifier"/>.
/// </summary>
public sealed class MessageToastTests
{
    private const string RoomId = "room-crm-frontend";

    private const string Slug = "crm-frontend";

    private const string Display = "CRM Фронтенд";

    private const string MessageId = "msg-arrived";

    private const string Text = "@i.zviagintsev посмотри, пожалуйста, падение сборки";

    /// <summary>
    /// Step 5 stands before step 7 for a reason: the human is told at once, and the classifier
    /// takes as long as it takes. So the toast is there while the agent has not been called.
    /// </summary>
    [Fact]
    public async Task PersonalMessageRaisesAToastWithoutWaitingForTheAgent()
    {
        var world = WorldWithIncoming(ServerJson.PersonMention(TestWorld.MyUserId));

        await world.Watcher.RunAsync();

        Assert.Single(world.Notifications.Posted);
        Assert.Empty(world.Agent.Calls);
    }

    /// <summary>
    /// SPEC §9: <c>@all</c> and <c>@here</c> concern the user without being addressed to him, and
    /// they are answered by the room's summary (§10) rather than by a toast apiece.
    /// </summary>
    [Fact]
    public async Task AnnouncementToEveryoneRaisesNoToast()
    {
        var world = WorldWithIncoming(ServerJson.EveryoneMention("all"));

        await world.Watcher.RunAsync();

        Assert.Empty(world.Notifications.Posted);
    }

    [Fact]
    public async Task MessageThatConcernsNobodyRaisesNoToast()
    {
        var world = WorldWithIncoming();

        await world.Watcher.RunAsync();

        Assert.Empty(world.Notifications.Posted);
    }

    /// <summary>
    /// SPEC §2, §4: the room is named the way the human knows it — <c>fname</c>, the only name
    /// the client shows. A toast naming the slug, or worse the id, is a toast the reader has to
    /// go and decode.
    /// </summary>
    [Fact]
    public async Task ToastNamesTheRoomTheHumanKnows()
    {
        var world = WorldWithIncoming(ServerJson.PersonMention(TestWorld.MyUserId));

        await world.Watcher.RunAsync();

        Assert.Equal(Display, world.Notifications.Posted.Single().Room);
    }

    /// <summary>
    /// SPEC §2: the toast says what kind of thing happened before it says anything else. Without
    /// a title of its own the Windows toast fills the line with the name of the executable —
    /// which the reader already knows and cannot act on.
    /// </summary>
    [Fact]
    public async Task ToastAboutAMessageIsTitledAsANewMessage()
    {
        var world = WorldWithIncoming(ServerJson.PersonMention(TestWorld.MyUserId));

        await world.Watcher.RunAsync();

        Assert.Equal(NotificationKind.Message, world.Notifications.Posted.Single().Kind);
    }

    /// <inheritdoc cref="ToastAboutAMessageIsTitledAsANewMessage"/>
    [Fact]
    public async Task TitleOfAMessageToastIsTheWordingOfSpec2()
    {
        var world = WorldWithIncoming(ServerJson.PersonMention(TestWorld.MyUserId));

        await world.Watcher.RunAsync();

        Assert.Equal("Новое сообщение", world.Notifications.Posted.Single().Title);
    }

    /// <summary>And the gist, or the toast says only that something happened somewhere.</summary>
    [Fact]
    public async Task ToastCarriesTheGistOfTheMessage()
    {
        var world = WorldWithIncoming(ServerJson.PersonMention(TestWorld.MyUserId));

        await world.Watcher.RunAsync();

        Assert.Contains("падение сборки", world.Notifications.Posted.Single().Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §2: the token reaches no log line at any level, and a toast is a line on a screen
    /// other people can be looking at. The rule is checked on a notifier that did receive
    /// something, or it would pass on an implementation that posts nothing at all.
    /// </summary>
    [Fact]
    public async Task NoToastCarriesTheToken()
    {
        var world = WorldWithIncoming(ServerJson.PersonMention(TestWorld.MyUserId));

        await world.Watcher.RunAsync();

        Assert.DoesNotContain(
            world.Notifications.Posted,
            toast => (toast.Room + toast.Text).Contains(TestWorld.Token, StringComparison.Ordinal));
    }

    /// <summary>
    /// One tick over one room whose delta brings one new message. <c>depth='none'</c> keeps the
    /// backwards walk out of it — the toast is about the tail, and history raised by the walk
    /// raises nothing (SPEC §9).
    /// </summary>
    private static TestWorld WorldWithIncoming(params string[] mentions)
    {
        var world = new TestWorld();

        world.AddRoom(
            RoomId,
            RoomKind.Channel,
            RoomDepth.None,
            RoomAttention.Mentions,
            syncedFrom: TestWorld.Now.AddDays(-2));

        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(RoomId, "c", TestWorld.Now.AddSeconds(-30), Slug, Display));

        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            ServerJson.Message(
                MessageId,
                RoomId,
                TestWorld.Now.AddSeconds(-40),
                text: Text,
                mentions: mentions),
        ]);

        world.Fake.Deleted = ServerJson.SyncPage();

        return world;
    }
}
