namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// The toast queue of SPEC §2 without a screen and without a system tool: it keeps what was
/// posted and counts the drains. <see cref="Gate"/> is the slow system tool — a drain that does
/// not come back until the test lets it — which is how "the toast is sent outside the tick" is
/// checked without a real half-second.
/// </summary>
internal sealed class RecordingNotifier : INotifier
{
    private readonly List<Notification> _posted = [];
    private int _drains;

    /// <summary>Every toast handed over, in order.</summary>
    public IReadOnlyList<Notification> Posted
    {
        get
        {
            lock (_posted)
            {
                return _posted.ToList();
            }
        }
    }

    /// <summary>How many times the host asked for the posted toasts to be shown.</summary>
    public int Drains => Volatile.Read(ref _drains);

    /// <summary>What a drain waits for. Completed by default — no system tool is slow.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    public void Post(Notification notification)
    {
        lock (_posted)
        {
            _posted.Add(notification);
        }
    }

    public async Task DrainAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _drains);

        try
        {
            await Gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Shutting the watcher down while a toast is on screen is ordinary.
        }
    }
}
