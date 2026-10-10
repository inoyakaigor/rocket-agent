namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/35 — the address of a message, so a run in the list can be opened rather than
/// hunted for.
///
/// Built out of the cache and nothing else. The shapes below are measured on the live one: all
/// three kinds of room carry a <c>name</c> that is the path, and a direct room's name is the
/// other person's username.
/// </summary>
public sealed class MessageLinkTests
{
    private static readonly Uri Server = new("https://workzone.chat/");

    [Theory]
    [InlineData(RoomKind.Channel, "Serbia", "https://workzone.chat/channel/Serbia?msg=msg-1")]
    [InlineData(RoomKind.PrivateGroup, "FT-25_CRM_team", "https://workzone.chat/group/FT-25_CRM_team?msg=msg-1")]
    [InlineData(RoomKind.Direct, "o.popov", "https://workzone.chat/direct/o.popov?msg=msg-1")]
    public void EachKindOfRoomHasItsOwnPath(RoomKind kind, string name, string expected)
    {
        Assert.Equal(expected, MessageLink.For(Server, Room(kind, name), "msg-1"));
    }

    /// <summary>
    /// The path is <c>name</c> and never <c>fname</c>. A private group can have a generated name
    /// and a human title beside it — measured on the live cache — and only the first is a path.
    /// </summary>
    [Fact]
    public void ThePathIsTheNameAndNotTheTitle()
    {
        var room = Room(RoomKind.PrivateGroup, "dwkZ4oNwsAdrBcHqH") with
        {
            Fname = "BF-10716_BF-8987_[Keycloak] Интеграция провейдеров соц сетей",
        };

        Assert.Equal("https://workzone.chat/group/dwkZ4oNwsAdrBcHqH?msg=msg-1", MessageLink.For(Server, room, "msg-1"));
    }

    /// <summary>
    /// What cannot be composed is left empty. A link that opens the wrong room is worse than a
    /// row without one, because a wrong link is acted on.
    /// </summary>
    [Fact]
    public void WhatCannotBeComposedIsNull()
    {
        Assert.Null(MessageLink.For(Server, Room(RoomKind.Channel, "Serbia"), messageId: null));
        Assert.Null(MessageLink.For(Server, room: null, "msg-1"));
        Assert.Null(MessageLink.For(server: null, Room(RoomKind.Channel, "Serbia"), "msg-1"));
        Assert.Null(MessageLink.For(Server, Room(RoomKind.Channel, string.Empty), "msg-1"));
    }

    /// <summary>
    /// A name with a space or a slash in it still makes one path segment and not two.
    /// </summary>
    [Fact]
    public void AnAwkwardNameIsEscaped()
    {
        var link = MessageLink.For(Server, Room(RoomKind.Channel, "two words/and"), "msg-1");

        Assert.Equal("https://workzone.chat/channel/two%20words%2Fand?msg=msg-1", link);
    }

    /// <summary>
    /// A server address written with a path keeps it — the file says <c>[server] url</c> and a
    /// Rocket.Chat behind a prefix is a thing people have.
    /// </summary>
    [Fact]
    public void AServerUnderAPathKeepsIt()
    {
        var link = MessageLink.For(new Uri("https://example.com/chat/"), Room(RoomKind.Channel, "Serbia"), "msg-1");

        Assert.Equal("https://example.com/chat/channel/Serbia?msg=msg-1", link);
    }

    /// <summary>
    /// And it is on the row the list hands out, which is the whole point: the person reading
    /// <c>list_runs</c> has the room and the first line, and used to have to go find the message
    /// by hand.
    /// </summary>
    [Fact]
    public async Task ARunInTheListCarriesTheLinkToItsMessage()
    {
        var world = new Fakes.TestWorld();
        var room = world.AddRoom("room-crm", RoomKind.PrivateGroup);
        var arrived = await world.IncomingAsync(
            Fakes.ServerJson.Message("msg-approve", "room-crm", Fakes.TestWorld.Now.AddMinutes(-5)));
        var message = await world.Mentions.UpsertAsync(arrived, room);

        world.Runs.Add(new AgentRun
        {
            Id = 0,
            SubjectId = message.Id,
            Category = "question",
            Mode = "ask",
            Status = RunStatus.WaitingUser,
            Report = "нужен твой ответ",
            QueuedAt = Fakes.TestWorld.Now.AddMinutes(-4),
            FinishedAt = Fakes.TestWorld.Now.AddMinutes(-3),
        });

        var listed = world.Operations.ListRuns().Single();

        Assert.Equal(
            $"https://workzone.chat/group/{room.Name}?msg={message.Id}",
            listed.Link);
    }

    private static Room Room(RoomKind kind, string name) => new()
    {
        Id = "room-1",
        Kind = kind,
        Name = name,
        Fname = name,
    };
}
