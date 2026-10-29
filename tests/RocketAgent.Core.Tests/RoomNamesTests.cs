using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4, §5, §9 — where a room's two names come from. <c>rooms.get</c> leaves both empty on
/// a direct message, so a personal chat would sit in <c>list_rooms</c> under its room id and the
/// agent could not answer "what did Popov write". <c>subscriptions.get</c> is the one endpoint
/// that carries both: <c>name</c> is the login and <c>fname</c> the human name.
/// </summary>
public sealed class RoomNamesTests
{
    private const string DirectId = "2FYGnRDpcY3LmL3oRENwdgTR5ke3Sp6ZHo";

    private const string Login = "i.chsherbakov";

    private const string Human = "Ivan Chsherbakov";

    /// <summary>
    /// The measured shape of a direct message in <c>rooms.get</c>: no <c>name</c>, no
    /// <c>fname</c>. Kept as a test so the fallback below is exercised against the real answer
    /// and not against a fixture that quietly grew a name.
    /// </summary>
    [Fact]
    public async Task DirectRoomArrivesFromRoomsGetWithoutEitherName()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.DirectRoom(DirectId, TestWorld.Now));

        await world.Watcher.RunAsync();

        var room = world.Rooms.Find(DirectId)!;
        Assert.Null(room.Name);
        Assert.Null(room.Fname);
    }

    /// <summary>
    /// Both names, from the one endpoint that has both. The login goes to <c>name</c> and the
    /// human name to <c>fname</c>, which is the pair SPEC §4 already has columns for.
    /// </summary>
    [Fact]
    public async Task SubscriptionGivesTheDirectRoomBothItsNames()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.DirectRoom(DirectId, TestWorld.Now));
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(DirectId, "d", TestWorld.Now, Login, Human));

        await world.Watcher.RunAsync();

        var room = world.Rooms.Find(DirectId)!;
        Assert.Equal(Login, room.Name);
        Assert.Equal(Human, room.Fname);
    }

    /// <summary>
    /// docs/bugs/41 — a room's type is not fixed for its life, and the subscription carries the
    /// current one in the same answer as the names.
    ///
    /// Measured on the live cache: <c>P2_FT_33_…_support</c> was addressed <c>/group/</c> by
    /// the server through September and <c>/channel/</c> through October — somebody made it
    /// public — while the row kept saying <c>p</c> because the kind was written once at first
    /// sight and never again. The link built from it answered «Комната не найдена».
    /// </summary>
    [Fact]
    public async Task ARoomThatChangedTypeIsBroughtInLine()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room("room-support", "p", TestWorld.Now, name: "P2_FT_33_support"));

        await world.Watcher.RunAsync();
        Assert.Equal(RoomKind.PrivateGroup, world.Rooms.Find("room-support")!.Kind);

        world.Fake.RoomsGet = ServerJson.RoomsGet();
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(
                "room-support", "c", TestWorld.Now.AddMinutes(1), "P2_FT_33_support"));

        await world.Watcher.RunAsync();

        Assert.Equal(RoomKind.Channel, world.Rooms.Find("room-support")!.Kind);
    }

    /// <summary>
    /// And the link follows, which is where the staleness was visible: a public channel is
    /// <c>/channel/</c>, and <c>/group/</c> on the same name is a room the client cannot find.
    /// </summary>
    [Fact]
    public async Task TheLinkFollowsTheNewType()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room("room-support", "p", TestWorld.Now, name: "P2_FT_33_support"));

        await world.Watcher.RunAsync();

        world.Fake.RoomsGet = ServerJson.RoomsGet();
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(
                "room-support", "c", TestWorld.Now.AddMinutes(1), "P2_FT_33_support"));

        await world.Watcher.RunAsync();

        Assert.Equal(
            "https://workzone.chat/channel/P2_FT_33_support?msg=msg-1",
            MessageLink.For(
                new Uri("https://workzone.chat/"), world.Rooms.Find("room-support"), "msg-1"));
    }

    /// <summary>
    /// A subscription whose <c>t</c> this build cannot read leaves the stored kind alone, the
    /// same way an absent name does. Guessing would be worse than keeping what is known.
    /// </summary>
    [Fact]
    public async Task AnUnknownTypeLeavesTheStoredKindAlone()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room("room-crm", "p", TestWorld.Now, name: "CRM-Frontend"));

        await world.Watcher.RunAsync();

        world.Fake.RoomsGet = ServerJson.RoomsGet();
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription("room-crm", "l", TestWorld.Now.AddMinutes(1), "CRM-Frontend"));

        await world.Watcher.RunAsync();

        Assert.Equal(RoomKind.PrivateGroup, world.Rooms.Find("room-crm")!.Kind);
    }

    /// <summary>
    /// A room the subscription delta has not spoken about keeps what <c>rooms.get</c> said. The
    /// two endpoints are not rivals: one is the source of change, the other of names.
    /// </summary>
    [Fact]
    public async Task RoomWithoutASubscriptionKeepsTheNameRoomsGetGave()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room("room-crm", "p", TestWorld.Now, name: "CRM-Frontend"));

        await world.Watcher.RunAsync();

        Assert.Equal("CRM-Frontend", world.Rooms.Find("room-crm")!.Name);
    }

    /// <summary>
    /// A rename has to arrive. The second tick asks with <c>updatedSince</c> at the latest
    /// subscription it has seen, so the answer is a delta and not the whole list of 195 again.
    /// </summary>
    [Fact]
    public async Task SecondTickAsksForSubscriptionsChangedSinceTheLastOne()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.DirectRoom(DirectId, TestWorld.Now));
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(DirectId, "d", TestWorld.Now, Login, Human));

        await world.Watcher.RunAsync();
        await world.Watcher.RunAsync();

        var asked = world.Handler.Requests
            .Where(r => r.Path == RocketEndpoints.SubscriptionsGet)
            .ToList();

        Assert.Equal(2, asked.Count);
        Assert.Null(asked[0].Query("updatedSince"));
        Assert.Equal(RocketTime.ToIso(TestWorld.Now), asked[1].Query("updatedSince"));
    }

    /// <summary>
    /// A renamed subscription overwrites the stored pair: the human name is the one thing in the
    /// row that a person changes on purpose.
    /// </summary>
    [Fact]
    public async Task RenameInASubscriptionReachesTheStoredRoom()
    {
        var world = new TestWorld();
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.DirectRoom(DirectId, TestWorld.Now));
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(DirectId, "d", TestWorld.Now, Login, Human));

        await world.Watcher.RunAsync();

        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(DirectId, "d", TestWorld.Now.AddMinutes(1), Login, "Ivan C."));

        await world.Watcher.RunAsync();

        Assert.Equal("Ivan C.", world.Rooms.Find(DirectId)!.Fname);
    }

    /// <summary>
    /// The room that is already in the cache is the normal case, not the exception. A watcher
    /// running against a cache filled before this endpoint existed sees almost nothing in
    /// <c>rooms.get</c>'s delta — that is the whole point of the delta — so names applied only to
    /// what arrives there would reach the two rooms that happened to be busy this minute and
    /// leave the other hundred and ninety under their identifiers forever.
    /// </summary>
    [Fact]
    public async Task StoredRoomIsNamedEvenWhenRoomsGetSaysNothingAboutIt()
    {
        var world = new TestWorld();
        world.Rooms.Save(world.AddRoom(DirectId, RoomKind.Direct) with { Name = null, Fname = null });
        world.Fake.RoomsGet = ServerJson.RoomsGet();
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(DirectId, "d", TestWorld.Now, Login, Human));

        await world.Watcher.RunAsync();

        var room = world.Rooms.Find(DirectId)!;
        Assert.Equal(Login, room.Name);
        Assert.Equal(Human, room.Fname);
    }

    /// <summary>
    /// And a room whose names are already right is not written again: a save per room per tick
    /// would rewrite the whole table once a minute for nothing.
    /// </summary>
    [Fact]
    public async Task ARoomAlreadyCarryingItsNamesIsNotWrittenAgain()
    {
        var world = new TestWorld();
        world.Rooms.Save(world.AddRoom(DirectId, RoomKind.Direct) with { Name = Login, Fname = Human });
        world.Fake.RoomsGet = ServerJson.RoomsGet();
        world.Fake.Subscriptions = ServerJson.Subscriptions(
            ServerJson.Subscription(DirectId, "d", TestWorld.Now, Login, Human));

        var before = world.Rooms.Saves;
        await world.Watcher.RunAsync();

        Assert.Equal(before, world.Rooms.Saves);
    }

    /// <summary>
    /// SPEC §5: the endpoint is in the allowlist, and the allowlist is the whole of what the
    /// client may reach.
    /// </summary>
    [Fact]
    public void SubscriptionsGetIsOnTheAllowlist() =>
        Assert.Contains(RocketEndpoints.SubscriptionsGet, RocketEndpoints.Allowlist);
}
