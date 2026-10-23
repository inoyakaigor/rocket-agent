namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The log of a human command that runs beside the collector (docs/bugs/39): stderr, because
/// the collector owns <c>watcher.log</c> for as long as it is up and a second writer there
/// loses half the lines (docs/bugs/23).
///
/// stderr and not stdout for the same reason the reader does it that way: stdout is the answer
/// the caller reads, and a diagnostic line in it would be read back as part of that answer
/// (SPEC §11).
/// </summary>
public sealed class ConsoleLogSink : ILogSink
{
    public void Write(LogLevel level, string message) =>
        Console.Error.WriteLine($"{level.ToString().ToLowerInvariant()}: {Trace.Mark(message)}");
}
