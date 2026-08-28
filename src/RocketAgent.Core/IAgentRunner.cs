namespace RocketAgent.Core;

/// <summary>
/// Starting the external command of <c>[agent]</c> (SPEC §10). Behind an interface because the
/// implementation spawns a process: queueing, statuses and which step may run at all are
/// decidable without one, and a test that had to start <c>claude -p</c> to check them would be
/// checking the machine instead.
/// </summary>
public interface IAgentRunner
{
    /// <summary>Step 1 — one call per message, and no right to act.</summary>
    Task<ClassifierVerdict> ClassifyAsync(
        ClassifierRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Step 1 for the other reason a run exists (SPEC §10): one call over a whole room's batch.
    /// Additive next to <see cref="ClassifyAsync"/> rather than a widening of it — the personal
    /// run keeps taking exactly one message, and a batch of one would not be the same thing.
    /// </summary>
    Task<ClassifierVerdict> ClassifyDigestAsync(
        DigestRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Step 2 — the report that lands in <c>agent_runs.report</c>.</summary>
    Task<string> ExecuteAsync(
        ExecutorRequest request,
        CancellationToken cancellationToken = default);
}
