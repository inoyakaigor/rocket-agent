using System.Text;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/31 — the console copy of the log, and the one thing it must never do: hold up the
/// collector.
///
/// With Windows QuickEdit on, a click in the window puts it into selection and the process
/// blocks on its next write until the selection is released. Measured on the live log: one tick
/// spanned 4 hours 50 minutes between two of its own HTTP calls and resumed the moment the
/// person pressed Enter.
/// </summary>
public sealed class ConsoleEchoTests
{
    /// <summary>
    /// The defect itself: a console that does not return must not stop the thread that handed
    /// the line over.
    /// </summary>
    [Fact]
    public void AConsoleThatBlocksDoesNotHoldUpTheCaller()
    {
        using var held = new ManualResetEventSlim(false);
        using var echo = new ConsoleEcho(new BlockingWriter(held));

        var writing = Task.Run(() =>
        {
            for (var at = 0; at < 50; at++)
            {
                echo.Write($"строка {at}\n");
            }
        });

        Assert.True(writing.Wait(TimeSpan.FromSeconds(5)), "запись в лог ждала консоль");
        held.Set();
    }

    /// <summary>And the lines do arrive once the window is let go.</summary>
    [Fact]
    public void TheLinesArriveOnceTheConsoleIsReleased()
    {
        using var held = new ManualResetEventSlim(false);
        var writer = new BlockingWriter(held);

        using (var echo = new ConsoleEcho(writer))
        {
            echo.Write("строка\n");
            held.Set();
        }

        Assert.Contains("строка", writer.Written, StringComparison.Ordinal);
    }

    /// <summary>
    /// A window held long enough to fill the queue costs lines, and the drop is announced rather
    /// than silent. The file has every one of them, and the line says where to look — SPEC §10
    /// draws the same rule for a shortened summary: cutting without saying so is a lie about
    /// completeness.
    /// </summary>
    [Fact]
    public void LinesDroppedWhileTheConsoleWasHeldAreAnnounced()
    {
        using var held = new ManualResetEventSlim(false);
        var writer = new BlockingWriter(held);

        using (var echo = new ConsoleEcho(writer))
        {
            for (var at = 0; at < ConsoleEcho.Capacity + 500; at++)
            {
                echo.Write($"строка {at}\n");
            }

            held.Set();
        }

        Assert.Contains("не показано", writer.Written, StringComparison.Ordinal);
        Assert.Contains("watcher.log", writer.Written, StringComparison.Ordinal);
    }

    /// <summary>
    /// A console that throws is not a reason to stop either — SPEC §2 already says a missing
    /// notification tool is a log line and not a refusal, and this is the same shape.
    /// </summary>
    [Fact]
    public void AConsoleThatThrowsIsSurvived()
    {
        using var echo = new ConsoleEcho(new ThrowingWriter());

        echo.Write("строка\n");
        echo.Write("ещё одна\n");
    }

    /// <summary>A console nobody holds: the ordinary case, and the line simply arrives.</summary>
    [Fact]
    public void AnUnblockedConsoleGetsTheLine()
    {
        var writer = new StringWriter();

        using (var echo = new ConsoleEcho(writer))
        {
            echo.Write("обычная строка\n");
        }

        Assert.Contains("обычная строка", writer.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The console of a window held in selection: every write waits.</summary>
    private sealed class BlockingWriter : TextWriter
    {
        private readonly ManualResetEventSlim _released;
        private readonly StringBuilder _written = new();

        public BlockingWriter(ManualResetEventSlim released) => _released = released;

        public override Encoding Encoding => Encoding.UTF8;

        public string Written
        {
            get
            {
                lock (_written)
                {
                    return _written.ToString();
                }
            }
        }

        public override void Write(string? value)
        {
            _released.Wait(TimeSpan.FromSeconds(10));

            lock (_written)
            {
                _written.Append(value);
            }
        }
    }

    private sealed class ThrowingWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(string? value) => throw new IOException("дескриптор закрыт");
    }
}
