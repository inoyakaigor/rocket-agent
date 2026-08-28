using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>SPEC §5, §6 — the tail goes through cursor-mode <c>chat.syncMessages</c> only.</summary>
public sealed class TailRequestShapeTests
{
    private const long WatermarkMs = 1_755_274_092_933;

    [Fact]
    public async Task TailUsesTheSyncMessagesEndpoint()
    {
        var world = new TestWorld();

        await world.Server.SyncMessagesAsync("room-x", SyncChain.Updated, WatermarkMs, RocketLimits.SyncPageCount);

        Assert.Equal(RocketEndpoints.SyncMessages, Assert.Single(world.Handler.Requests).Path);
    }

    [Fact]
    public async Task UpdatesChainCarriesTypeUpdated()
    {
        var world = new TestWorld();

        await world.Server.SyncMessagesAsync("room-x", SyncChain.Updated, WatermarkMs, RocketLimits.SyncPageCount);

        Assert.Equal("UPDATED", Assert.Single(world.Handler.Requests).Query("type"));
    }

    /// <summary>The <c>next</c> cursor accepts whole milliseconds and nothing else (SPEC §4, §6).</summary>
    [Fact]
    public async Task TailSendsNextAsWholeMilliseconds()
    {
        var world = new TestWorld();

        await world.Server.SyncMessagesAsync("room-x", SyncChain.Updated, WatermarkMs, RocketLimits.SyncPageCount);

        Assert.Equal("1755274092933", Assert.Single(world.Handler.Requests).Query("next"));
    }

    /// <summary>
    /// <c>count</c> is honoured in cursor mode, so it is stated explicitly (SPEC §5, §12.15).
    /// </summary>
    [Fact]
    public async Task TailSendsCountExplicitly()
    {
        var world = new TestWorld();

        await world.Server.SyncMessagesAsync("room-x", SyncChain.Updated, WatermarkMs, RocketLimits.SyncPageCount);

        Assert.Equal("200", Assert.Single(world.Handler.Requests).Query("count"));
    }

    /// <summary>
    /// In <c>lastUpdate</c> mode the server drops <c>count</c> and returns the whole room —
    /// 28 639 messages in one answer (SPEC §5, §12.12). The parameter is therefore never used.
    /// </summary>
    [Fact]
    public async Task NoRequestEverCarriesLastUpdate()
    {
        var world = Scenarios.BusyWatcherTick();

        await world.Watcher.RunAsync();

        Assert.DoesNotContain(world.Handler.Requests, r => r.HasQuery("lastUpdate"));
    }
}
