using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2, §5 — the picture a toast is shown under when a person wrote the message.
///
/// Measured live before any of this was written: <c>GET /avatar/&lt;username&gt;</c> answers 200
/// with <c>image/png</c> or <c>image/jpeg</c> and needs no credentials at all; the same path with
/// <c>room/&lt;rid&gt;</c> gives a room's own picture; <c>?format=png&amp;size=64</c> is ignored,
/// byte for byte, so the server does no resizing for us; the answer carries
/// <c>Last-Modified</c> and <c>Cache-Control: max-age=3600</c> but no <c>ETag</c>; and a
/// username nobody has answers <b>500</b>, not 404.
/// </summary>
public sealed class AvatarTests
{
    private const string DirectId = "2FYGnRDpcY3LmL3oRENwdgTR5ke3Sp6ZHo";

    private const string GroupId = "room-crm-frontend";

    /// <summary>
    /// A direct chat is a person, and the person is the room's <c>name</c> — which since §4 is
    /// the counterpart's login, the same word their messages are signed with.
    /// </summary>
    [Fact]
    public async Task ADirectChatIsFetchedByTheCounterpartsLogin()
    {
        var world = new TestWorld();
        var room = world.AddRoom(DirectId, RoomKind.Direct);
        world.Rooms.Save(room with { Name = "i.chsherbakov", Fname = "Ivan Chsherbakov" });

        var path = await world.Avatars.PathAsync(Notification.About(
            world.Rooms.Find(DirectId)!, "привет", NotificationKind.Message).Avatar!);

        Assert.NotNull(path);
        Assert.Single(world.AvatarRequests(), r => r.Path == "/avatar/i.chsherbakov");
    }

    /// <summary>A group has a picture of its own, and that is what the measurement found.</summary>
    [Fact]
    public async Task AGroupIsFetchedByItsRoomId()
    {
        var world = new TestWorld();
        world.AddRoom(GroupId, RoomKind.PrivateGroup);

        await world.Avatars.PathAsync(Notification.About(
            world.Rooms.Find(GroupId)!, "текст", NotificationKind.Message).Avatar!);

        Assert.Single(world.AvatarRequests(), r => r.Path == $"/avatar/room/{GroupId}");
    }

    /// <summary>
    /// The agent's toasts keep the mascot: they are not about a person, and an avatar there
    /// would say a colleague wrote what the agent wrote (SPEC §2).
    /// </summary>
    [Fact]
    public void AnAgentToastAsksForNoAvatar()
    {
        var world = new TestWorld();
        world.AddRoom(GroupId);

        Assert.Null(Notification.About(
            world.Rooms.Find(GroupId)!, "отчёт", NotificationKind.AgentDone).Avatar);
    }

    /// <summary>
    /// The second toast about the same person costs no request. A picture per notification would
    /// be a download per message in a busy chat, for a face that changes twice a year.
    /// </summary>
    [Fact]
    public async Task TheSameAvatarIsNotFetchedTwice()
    {
        var world = new TestWorld();
        world.AddRoom(GroupId);

        await world.Avatars.PathAsync($"room/{GroupId}");
        await world.Avatars.PathAsync($"room/{GroupId}");

        Assert.Single(world.AvatarRequests());
    }

    /// <summary>
    /// But it is re-fetched once it is a day old. Faces do change, and the answer carries no
    /// ETag to ask cheaply with — so the choice is a period, and a day is well past the hour the
    /// server itself suggests caching for.
    /// </summary>
    [Fact]
    public async Task AStaleAvatarIsFetchedAgain()
    {
        var world = new TestWorld();
        world.AddRoom(GroupId);

        await world.Avatars.PathAsync($"room/{GroupId}");
        world.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        await world.Avatars.PathAsync($"room/{GroupId}");

        Assert.Equal(2, world.AvatarRequests().Count);
    }

    /// <summary>
    /// A refused avatar is no avatar and never a lost toast. The measurement says an unknown
    /// username answers 500, so this is not a corner case — it is what a renamed or deleted
    /// account does, and the toast still has to reach the screen with the product icon on it.
    /// </summary>
    [Fact]
    public async Task ARefusedAvatarIsNullRatherThanAThrow()
    {
        var world = new TestWorld();
        world.AddRoom(GroupId);
        world.Fake.Failure = _ => FakeReply.Error(System.Net.HttpStatusCode.InternalServerError);

        Assert.Null(await world.Avatars.PathAsync($"room/{GroupId}"));
    }

    /// <summary>
    /// The extension follows the content type, because the measurement found both png and jpeg
    /// in one workspace and the toast tools read the file, not our opinion of it.
    /// </summary>
    [Fact]
    public async Task TheExtensionFollowsTheContentType()
    {
        var world = new TestWorld();
        world.Fake.AvatarContentType = "image/jpeg";

        var path = await world.Avatars.PathAsync("o.popov");

        Assert.EndsWith(".jpg", path!, StringComparison.Ordinal);
    }

    /// <summary>
    /// A room key carries a slash, and a slash is not a file name. The key is what the request
    /// path is built from, so it cannot be sanitised there — only on the way to disk.
    /// </summary>
    [Fact]
    public async Task ARoomKeyLandsOnDiskWithoutItsSlash()
    {
        var world = new TestWorld();

        var path = await world.Avatars.PathAsync($"room/{GroupId}");

        Assert.DoesNotContain($"room{Path.DirectorySeparatorChar}", path!, StringComparison.Ordinal);
        Assert.True(File.Exists(path));
    }
}
