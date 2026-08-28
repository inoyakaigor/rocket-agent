using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4, §6 — UPDATED and DELETED are two independent chains that share nothing but
/// the room. Merging them would silently lose one of the two watermarks.
/// </summary>
public sealed class DeletesChainSeparationTests
{
    private const string RoomId = "room-delta";
    private const long UpdatesMs = 1_755_274_092_933;
    private const long DeletesMs = 1_755_100_000_111;

    private static TestWorld World()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.Channel, syncedUpdatesMs: UpdatesMs, syncedDeletesMs: DeletesMs);
        return world;
    }

    [Fact]
    public async Task TailRunsTheTwoChainsAsTwoSeparateRequests()
    {
        var world = World();

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.Equal(
            new[] { "DELETED", "UPDATED" },
            world.SyncRequests().Select(r => r.Query("type")).Order().ToArray());
    }

    [Fact]
    public async Task DeletesChainCarriesTypeDeleted()
    {
        var world = World();

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.Single(world.SyncRequests("DELETED"));
    }

    [Fact]
    public async Task DeletesChainCarriesItsOwnWatermarkNotTheUpdatesOne()
    {
        var world = World();

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.Equal("1755100000111", Assert.Single(world.SyncRequests("DELETED")).Query("next"));
    }

    [Fact]
    public async Task UpdatesChainCarriesItsOwnWatermark()
    {
        var world = World();

        await world.Tail.SyncRoomAsync(RoomId);

        Assert.Equal("1755274092933", Assert.Single(world.SyncRequests("UPDATED")).Query("next"));
    }
}
