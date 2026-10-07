using System.Globalization;
using System.Threading.Channels;

namespace RocketAgent.Watcher;

/// <summary>
/// The copy of the log that goes to the console, written by a thread of its own
/// (docs/bugs/31).
///
/// SPEC §2 wants a watcher started by hand to show its work, and that is all this is — the
/// record is the file. It got its own thread because writing to a console is not a safe thing
/// to do on the thread that collects: with Windows QuickEdit on, a click in the window puts it
/// into selection and the next write by the process blocks until the selection is released.
/// Measured: one tick spanned 4 hours 50 minutes between two of its own HTTP calls, and started
/// moving the moment the person pressed Enter.
///
/// So the collector hands a line over and goes on. If the console is held long enough for the
/// queue to fill, lines are dropped and the drop is announced the moment it unblocks —
/// shortening the output in silence is the one thing worse than shortening it, and the file has
/// every line anyway.
/// </summary>
public sealed class ConsoleEcho : IDisposable
{
    /// <summary>
    /// How many lines may wait while the console is busy. A tick over forty rooms writes about
    /// eighty lines, so this is a few ticks' worth: enough that reading a line or selecting a
    /// word costs nothing, and far too little to ride out a window held for hours — which is
    /// deliberate, because the answer there is to drop and say so rather than to grow.
    /// </summary>
    public const int Capacity = 1024;

    /// <summary>
    /// How long <see cref="Dispose"/> waits for the queue to drain. A watcher being closed while
    /// its window is still held in selection must not hang on the way out; the file is flushed
    /// per line and has lost nothing.
    /// </summary>
    private static readonly TimeSpan Farewell = TimeSpan.FromSeconds(2);

    private readonly Channel<string> _waiting = Channel.CreateBounded<string>(
        new BoundedChannelOptions(Capacity)
        {
            // Wait, and never DropWrite, although dropping is what happens: DropWrite throws the
            // newest line away and answers that it wrote it, so the count below would always be
            // zero and the drop would be exactly as silent as the defect this fixes. With Wait,
            // TryWrite still does not block — it refuses, and a refusal is countable.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });

    private readonly TextWriter _console;
    private readonly Task _pump;
    private int _dropped;

    /// <param name="console">
    /// Where the copy goes — <see cref="Console.Error"/> in the product. A seam, because the
    /// whole point of this class is what happens when that writer blocks, and a test cannot
    /// block the real console.
    /// </param>
    public ConsoleEcho(TextWriter console)
    {
        _console = console;
        _pump = Task.Run(PumpAsync);
    }

    /// <summary>
    /// Hands one line over and returns at once. Never throws: a collector that stopped because
    /// its console did would be the failure this class exists to end.
    /// </summary>
    public void Write(string line)
    {
        if (!_waiting.Writer.TryWrite(line))
        {
            Interlocked.Increment(ref _dropped);
        }
    }

    public void Dispose()
    {
        _waiting.Writer.TryComplete();

        try
        {
            _pump.Wait(Farewell);
        }
        catch (AggregateException)
        {
            // The pump swallows its own trouble; this is the lost race on the way out.
        }
    }

    private async Task PumpAsync()
    {
        await foreach (var line in _waiting.Reader.ReadAllAsync())
        {
            try
            {
                // Blocks for as long as the window is held, and that is now nobody's problem but
                // this thread's.
                _console.Write(line);

                if (Interlocked.Exchange(ref _dropped, 0) is var dropped and > 0)
                {
                    _console.Write(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"[окно консоли было занято, {dropped} строк не показано — они в watcher.log]\n"));
                }
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                // No console to write to, or it went away. SPEC §2: that is not a reason to stop.
            }
        }
    }
}
