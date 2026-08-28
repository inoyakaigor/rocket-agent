using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>SPEC §5, §6 — the shape of one page of the backwards walk.</summary>
public sealed class BackfillRequestShapeTests
{
    [Theory]
    [InlineData(RoomKind.Channel, RocketEndpoints.ChannelsHistory)]
    [InlineData(RoomKind.PrivateGroup, RocketEndpoints.GroupsHistory)]
    [InlineData(RoomKind.Direct, RocketEndpoints.ImHistory)]
    public async Task HistoryEndpointIsChosenByRoomKind(RoomKind kind, string expectedPath)
    {
        var world = new TestWorld();

        await world.Server.GetHistoryAsync("room-x", kind, null, RocketLimits.HistoryPageCount);

        Assert.Equal(expectedPath, Assert.Single(world.Handler.Requests).Path);
    }

    /// <summary>
    /// Without it thread replies fall out of history, and 55% of a live working group's
    /// messages are thread replies (SPEC §5, §12.4).
    /// </summary>
    [Fact]
    public async Task HistoryRequestAlwaysCarriesShowThreadMessagesTrue()
    {
        var world = new TestWorld();

        await world.Server.GetHistoryAsync("room-x", RoomKind.Channel, null, RocketLimits.HistoryPageCount);

        Assert.Equal("true", Assert.Single(world.HistoryRequests()).Query("showThreadMessages"));
    }

    [Fact]
    public async Task HistoryRequestCarriesCountTwoHundred()
    {
        var world = new TestWorld();

        await world.Server.GetHistoryAsync("room-x", RoomKind.Channel, null, RocketLimits.HistoryPageCount);

        Assert.Equal("200", Assert.Single(world.HistoryRequests()).Query("count"));
    }

    /// <summary>
    /// The walk's cursor is <c>synced_from</c> and it travels as <c>latest</c> (SPEC §6).
    /// </summary>
    [Fact]
    public async Task BackwardsWalkSendsSyncedFromAsLatest()
    {
        var syncedFrom = new DateTimeOffset(2026, 5, 18, 7, 16, 54, 321, TimeSpan.Zero);
        var world = new TestWorld();
        world.AddRoom("room-walk", RoomKind.Channel, RoomDepth.Full, syncedFrom: syncedFrom);

        await world.Backfill.RunTickAsync();

        Assert.Equal("2026-05-18T07:16:54.321Z", Assert.Single(world.HistoryRequests()).Query("latest"));
    }
}
