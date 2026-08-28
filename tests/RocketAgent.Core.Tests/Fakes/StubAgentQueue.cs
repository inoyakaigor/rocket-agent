namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// The queue of SPEC §10 without an agent process. <see cref="Gate"/> is the slow
/// <c>claude -p</c>: a run that does not come back until the test lets it, which is how "the
/// queue does not hold up the next tick" is checked without a real sleep.
/// </summary>
internal sealed class StubAgentQueue : IAgentQueue
{
    private int _pendingCalls;
    private int _digestCalls;

    public int PendingCalls => Volatile.Read(ref _pendingCalls);

    public int DigestCalls => Volatile.Read(ref _digestCalls);

    /// <summary>What a pending drain waits for. Completed by default — no agent is slow.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    public async Task RunPendingAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _pendingCalls);

        try
        {
            await Gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Shutting the watcher down while an agent is still running is ordinary, so the
            // stub ends quietly rather than making the loop deal with an exception.
        }
    }

    public Task<IReadOnlyList<AgentRun>> RunDigestsAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _digestCalls);
        return Task.FromResult<IReadOnlyList<AgentRun>>([]);
    }
}
