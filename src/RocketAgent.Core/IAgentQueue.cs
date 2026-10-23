namespace RocketAgent.Core;

/// <summary>
/// Carrying out what the tick queued (SPEC §10), as the host process sees it. Separate from
/// <see cref="IWatcherTick"/> because the two halves must not coalesce: SPEC §9 gives the tick
/// the queueing alone, so a slow <c>claude -p</c> may not hold up the next read.
/// </summary>
public interface IAgentQueue
{
    /// <summary>
    /// Runs left <see cref="RunStatus.Running"/> by a process that died, closed before the
    /// queue is touched (SPEC §10). On the interface and not only on the pipeline because the
    /// loop is what carries it out: done anywhere else it sits outside the promise that one bad
    /// step is a line in the log rather than the end of the watcher (docs/bugs/38).
    /// </summary>
    Task RecoverAsync(CancellationToken cancellationToken = default);

    /// <summary>Every run still sitting in the queue, one after another.</summary>
    Task RunPendingAsync(CancellationToken cancellationToken = default);

    /// <summary>The digest runs whose period has come round (SPEC §10).</summary>
    Task<IReadOnlyList<AgentRun>> RunDigestsAsync(CancellationToken cancellationToken = default);
}
