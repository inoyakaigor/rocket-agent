namespace RocketAgent.Core;

/// <summary>
/// One pass of the watcher loop, as the host process sees it (SPEC §9). The seam exists so the
/// loop can be driven without a server: what the loop owns is the cadence, the ordering and
/// what happens when a tick throws, and none of that is about which requests a tick makes.
/// </summary>
public interface IWatcherTick
{
    Task RunAsync(CancellationToken cancellationToken = default);
}
