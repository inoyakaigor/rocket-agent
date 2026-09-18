using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4, §11 — <c>search_messages</c> goes over the cache. Case folding is .NET's, so
/// Cyrillic folds like Latin; deleted messages stay in the answer with their mark, because
/// hiding them would answer "there was no such thing" about a message that existed and whose
/// text nobody else has any more.
/// </summary>
public sealed class SearchOperationTests
{
    private const string RoomId = "room-crm-frontend";

    [Fact]
    public async Task SearchFoldsCyrillicCase()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("m-1", roomId: RoomId, text: "Отчёт за июль готов"));

        var result = await world.Operations.SearchMessagesAsync("отчёт", roomId: null, limit: 10);

        Assert.Single(result.Messages);
    }

    [Fact]
    public async Task DeletedMessageStaysInTheSearchAnswer()
    {
        var world = WorldWithADeletedHit();

        var result = await world.Operations.SearchMessagesAsync("отчёт", roomId: null, limit: 10);

        Assert.Equal(new[] { "m-gone" }, result.Messages.Select(m => m.Id).ToArray());
    }

    [Fact]
    public async Task DeletedMessageComesBackCarryingItsMark()
    {
        var world = WorldWithADeletedHit();

        var result = await world.Operations.SearchMessagesAsync("отчёт", roomId: null, limit: 10);

        Assert.True(result.Messages.Single().Deleted);
    }

    /// <summary>
    /// docs/bugs/20 — the author alone is a question, and the operation answers it without a
    /// query. This is the shape «мои последние три сообщения в комнате», which nothing else here
    /// can express: mentions_me marks what was addressed to the user, never what he wrote.
    /// </summary>
    [Fact]
    public async Task AnAuthorAloneIsEnoughToSearch()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("m-1", roomId: RoomId, text: "готово", author: "i.zviagintsev"));
        world.Messages.Upsert(CacheRows.Message("m-2", roomId: RoomId, text: "принято", author: "o.popov"));

        var result = await world.Operations.SearchMessagesAsync(
            query: null,
            roomId: RoomId,
            limit: 10,
            author: "i.zviagintsev");

        Assert.Equal(["m-1"], result.Messages.Select(message => message.Id));
    }

    /// <summary>
    /// Neither filter is the tail of a room, and get_history answers that better — it catches
    /// the tail up from the server first. Refused rather than served, so the two operations
    /// cannot disagree about freshness.
    /// </summary>
    [Fact]
    public async Task SearchWithNeitherQueryNorAuthorIsRefused()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            world.Operations.SearchMessagesAsync(query: null, roomId: RoomId, limit: 10));

        Assert.Contains("get_history", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The room may be named rather than identified, like everywhere else (SPEC §4). Matching
    /// the id alone answered a name with "the watcher has not seen it" — which reads as "no
    /// such chat" and is what an agent passing a name back from list_rooms would get.
    /// </summary>
    [Fact]
    public async Task TheRoomMayBeGivenByName()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("m-1", roomId: RoomId, text: "Отчёт за июль готов"));

        var result = await world.Operations.SearchMessagesAsync(
            "отчёт",
            roomId: world.Rooms.Find(RoomId)!.Name,
            limit: 10);

        Assert.Single(result.Messages);
    }

    /// <summary>
    /// SPEC §11: the per-room freshness of a search is the whole of what the answer says about
    /// each room it touched, so it carries the name and the kind too. Without them the header of
    /// a search result was the identifier, while the same room read by get_history was named.
    /// </summary>
    [Fact]
    public async Task SearchFreshnessNamesTheRoom()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, kind: RoomKind.PrivateGroup, checkedAt: TestWorld.Now.AddSeconds(-1), fname: "CRM-Frontend");
        world.Messages.Upsert(CacheRows.Message("m-1", roomId: RoomId, text: "Отчёт за июль готов"));

        var result = await world.Operations.SearchMessagesAsync("отчёт", roomId: null, limit: 10);

        var room = result.Rooms.Single();
        Assert.Equal("CRM-Frontend", room.RoomName);
        Assert.Equal(RoomKind.PrivateGroup, room.Kind);
    }

    /// <summary>
    /// docs/bugs/21 — «меня тут упоминали» is a complete question. A live session answered it
    /// with "нет" while the Rocket client showed two mentions: the marked messages were days
    /// old, the tail it read did not reach them, and nothing took the mark as a filter.
    /// </summary>
    [Fact]
    public async Task TheMentionsMarkAloneIsEnoughToSearch()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message(
            "m-1", roomId: RoomId, text: "INC-16563 … @CRM", mentionsMe: MentionsMeState.Personal));
        world.Messages.Upsert(CacheRows.Message("m-2", roomId: RoomId, text: "починили"));

        var result = await world.Operations.SearchMessagesAsync(
            query: null,
            roomId: RoomId,
            limit: 10,
            mentions: [MentionsMeState.Personal]);

        Assert.Equal(["m-1"], result.Messages.Select(message => message.Id));
    }

    private static TestWorld WorldWithADeletedHit()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("m-gone", roomId: RoomId, text: "Отчёт за июль готов"));
        world.Messages.MarkDeleted("m-gone");

        return world;
    }
}
