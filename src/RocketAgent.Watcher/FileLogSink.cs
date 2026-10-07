using System.Globalization;
using System.Text;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// <c>logs\watcher.log</c> of SPEC §2. Every request the server client makes goes through here —
/// method, endpoint, room, status, record count — and that is what makes the prohibition below
/// checkable: without the lines, "the token is not in the log" would pass on a logger that
/// writes nothing at all.
///
/// **The token never reaches the file at any level.** Request headers are not logged, and the
/// sink writes the prepared string it was handed rather than dumping an object.
/// </summary>
public sealed class FileLogSink : ILogSink, IDisposable
{
    /// <summary>
    /// How large <c>watcher.log</c> is allowed to get before it is rolled over. SPEC §2 does not
    /// name a size; it names one file, and a single file that grows for months on a per-request
    /// line is a disk filling up in silence.
    /// </summary>
    public const long MaxBytes = 4 * 1024 * 1024;

    /// <summary>
    /// SPEC §2 keeps one generation: the stretch that was just explaining what went wrong is the
    /// stretch a human comes looking for, and everything older than that is of no use to anyone.
    /// </summary>
    private const string RolledSuffix = ".1";

    /// <summary>No byte order mark — the file is appended to, and a preamble per roll is noise.</summary>
    private static readonly Encoding LineEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _path;
    private readonly LogLevel _minimum;
    private readonly long _maxBytes;

    /// <summary>The watcher logs from the loop and from the agent drain beside it (SPEC §9).</summary>
    private readonly object _gate = new();

    /// <summary>The copy that goes to the window, on a thread of its own (docs/bugs/31).</summary>
    private readonly ConsoleEcho _echo;

    private FileStream _file;
    private long _length;

    /// <summary>
    /// Opens (or creates) the log file, creating <c>logs\</c> if it is not there.
    /// <paramref name="minimum"/> is the level below which a line is dropped;
    /// <paramref name="maxBytes"/> is the size the file is rolled over at.
    /// </summary>
    public FileLogSink(
        string path,
        LogLevel minimum = LogLevel.Info,
        long maxBytes = MaxBytes,
        TextWriter? console = null)
    {
        _path = path;
        _minimum = minimum;
        _maxBytes = maxBytes;
        _echo = new ConsoleEcho(console ?? Console.Error);

        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        // Opened at construction and not at the first line, so a level that drops everything
        // still leaves a file where a human expects to find one (SPEC §2).
        _file = Append(path);
        _length = _file.Length;
    }

    /// <summary>The file this sink writes to — <c>logs\watcher.log</c> under the data root.</summary>
    public static string PathUnder(string dataRoot) => CachePaths.LogFile(dataRoot);

    /// <summary>
    /// Appends one line. Once the file passes <see cref="MaxBytes"/> it is rolled over to
    /// <c>watcher.log.1</c> and a fresh file is started, so the live log cannot grow without
    /// bound and the previous stretch is still readable.
    /// </summary>
    public void Write(LogLevel level, string message)
    {
        if (level < _minimum)
        {
            return;
        }

        var line = LineEncoding.GetBytes(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} {level.ToString().ToLowerInvariant()} {Trace.Mark(message)}\n"));

        lock (_gate)
        {
            // Rolled before the line and not after it: rolling afterwards would let the live
            // file stand over the cap for as long as no further line arrives, and the cap is
            // about the bytes on disk rather than about the average.
            if (_length > 0 && _length + line.Length > _maxBytes)
            {
                Roll();
            }

            _file.Write(line);

            // Flushed per line: the log is read while the process is still running — that is
            // what it is for (SPEC §2).
            _file.Flush();
            _length += line.Length;
        }

        // SPEC §2: the same line to stderr, so a watcher started by hand shows its work. Under a
        // Scheduled Task there is no console and it goes nowhere, which costs nothing.
        //
        // Handed over rather than written here (docs/bugs/31): a console with QuickEdit on stops
        // the writing process for as long as a selection is held, and this thread is the one
        // collecting.
        _echo.Write(LineEncoding.GetString(line));
    }

    public void Dispose()
    {
        _echo.Dispose();
        _file.Dispose();
    }

    private static FileStream Append(string path) =>
        new(path, FileMode.Append, FileAccess.Write, FileShare.Read);

    private void Roll()
    {
        _file.Dispose();

        // One generation, so the previous roll is what gets overwritten.
        File.Move(_path, _path + RolledSuffix, overwrite: true);

        _file = Append(_path);
        _length = 0;
    }
}
