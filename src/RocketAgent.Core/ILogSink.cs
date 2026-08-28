namespace RocketAgent.Core;

/// <summary>
/// Where log lines go. The logger writes prepared strings and request headers are not
/// logged at all, so the token cannot reach the log at any level (SPEC §2).
/// </summary>
public interface ILogSink
{
    void Write(LogLevel level, string message);
}
