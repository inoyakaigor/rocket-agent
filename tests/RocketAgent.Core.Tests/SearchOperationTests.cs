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

    private static TestWorld WorldWithADeletedHit()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: TestWorld.Now.AddSeconds(-1));
        world.Messages.Upsert(CacheRows.Message("m-gone", roomId: RoomId, text: "Отчёт за июль готов"));
        world.Messages.MarkDeleted("m-gone");

        return world;
    }
}
