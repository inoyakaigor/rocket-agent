using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §6 — "the price of a tick is counted honestly": one <c>rooms.get</c> and one
/// <c>subscriptions.get</c>, plus two requests per changed room, plus one page of the backwards
/// walk. The second fixed request is the price of a room having a name at all: <c>rooms.get</c>
/// leaves a direct message without one. This is also the anchor
/// for <see cref="RequestPolicyTests"/>: a watcher that made no requests at all would
/// satisfy those "for every request" rules vacuously, and fail here.
/// </summary>
public sealed class WatcherTickCostTests
{
    [Fact]
    public async Task TickCostsTwoFixedRequestsPlusTwoDeltaRequestsPlusOneBackfillPage()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.Equal(5, world.Handler.Requests.Count);
    }

    [Fact]
    public async Task TickAsksRoomsGetExactlyOnce()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.Single(world.Handler.To(RocketEndpoints.RoomsGet));
    }
}
