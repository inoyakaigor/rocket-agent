namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// The pause between ticks, recorded and returned at once, plus the only way a test has of
/// ending an endless loop on purpose: after <c>after</c> pauses it cancels the token the loop
/// was started with. Sleeping for real would make every test about the cadence a test nobody
/// runs (SPEC §9).
/// </summary>
internal sealed class PacingDelay : IDelay
{
    private readonly CancellationTokenSource _stop;
    private readonly int _after;
    private readonly List<TimeSpan> _pauses = [];

    public PacingDelay(CancellationTokenSource stop, int after = 3)
    {
        _stop = stop;
        _after = after;
    }

    public IReadOnlyList<TimeSpan> Pauses
    {
        get
        {
            lock (_pauses)
            {
                return _pauses.ToList();
            }
        }
    }

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        int count;
        lock (_pauses)
        {
            _pauses.Add(duration);
            count = _pauses.Count;
        }

        if (count >= _after)
        {
            _stop.Cancel();
        }

        return Task.CompletedTask;
    }
}
