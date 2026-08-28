namespace RocketAgent.Core;

/// <summary>
/// Carrying out what the tick queued (SPEC §10), as the host process sees it. Separate from
/// <see cref="IWatcherTick"/> because the two halves must not coalesce: SPEC §9 gives the tick
/// the queueing alone, so a slow <c>claude -p</c> may not hold up the next read.
/// </summary>
public interface IAgentQueue
{
    /// <summary>Every run still sitting in the queue, one after another.</summary>
    Task RunPendingAsync(CancellationToken cancellationToken = default);

    /// <summary>The digest runs whose period has come round (SPEC §10).</summary>
    Task<IReadOnlyList<AgentRun>> RunDigestsAsync(CancellationToken cancellationToken = default);
}
