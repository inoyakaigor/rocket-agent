namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// Records the pauses that were asked for and returns at once. Sleeping for real in a test
/// would turn the <c>429</c> rule of SPEC §5 into a test nobody runs.
/// </summary>
internal sealed class RecordingDelay : IDelay
{
    private readonly List<TimeSpan> _pauses = [];

    public IReadOnlyList<TimeSpan> Pauses => _pauses;

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        _pauses.Add(duration);
        return Task.CompletedTask;
    }
}
