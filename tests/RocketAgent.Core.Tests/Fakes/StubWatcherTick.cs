namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// One tick of SPEC §9 without a server: it counts, it can be told to throw on a given pass, and
/// it says how many passes finished. The gap between <see cref="Started"/> and
/// <see cref="Completed"/> is what a test about cancellation looks at.
/// </summary>
internal sealed class StubWatcherTick : IWatcherTick
{
    private int _started;
    private int _completed;

    /// <summary>How many passes were entered.</summary>
    public int Started => Volatile.Read(ref _started);

    /// <summary>How many passes ran to the end without throwing.</summary>
    public int Completed => Volatile.Read(ref _completed);

    /// <summary>Given the number of the pass, the failure it should raise — or <c>null</c>.</summary>
    public Func<int, Exception?> Fails { get; set; } = _ => null;

    /// <summary>Called with the number of the pass, as it is entered.</summary>
    public Action<int>? OnStarted { get; set; }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var pass = Interlocked.Increment(ref _started);
        OnStarted?.Invoke(pass);

        // Yields so the loop cannot finish the tick synchronously: a host that only works when
        // the tick returns without ever awaiting is not the host we are describing.
        await Task.Yield();

        if (Fails(pass) is { } failure)
        {
            throw failure;
        }

        Interlocked.Increment(ref _completed);
    }
}
