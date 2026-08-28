using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §6 — "the price of a tick is counted honestly": one <c>rooms.get</c>, plus two
/// requests per changed room, plus one page of the backwards walk. This is also the anchor
/// for <see cref="RequestPolicyTests"/>: a watcher that made no requests at all would
/// satisfy those "for every request" rules vacuously, and fail here.
/// </summary>
public sealed class WatcherTickCostTests
{
    [Fact]
    public async Task TickCostsOneRoomsGetPlusTwoDeltaRequestsPlusOneBackfillPage()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.Equal(4, world.Handler.Requests.Count);
    }

    [Fact]
    public async Task TickAsksRoomsGetExactlyOnce()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.Single(world.Handler.To(RocketEndpoints.RoomsGet));
    }
}
