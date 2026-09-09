namespace RocketAgent.Core.Tests.Fakes;

/// <summary>Keeps every line at every level, so a leak has nowhere to hide.</summary>
internal sealed class CollectingLog : ILogSink
{
    private readonly List<(LogLevel Level, string Message)> _lines = [];

    public IReadOnlyList<(LogLevel Level, string Message)> Lines => _lines;

    public IEnumerable<string> Messages => _lines.Select(l => l.Message);

    public void Write(LogLevel level, string message) => _lines.Add((level, Trace.Mark(message)));
}
