namespace RocketAgent.Watcher;

/// <summary>
/// What a watcher command answers with: zero on success, non-zero on a refusal, and the text of
/// a refusal on stderr (SPEC §11).
/// </summary>
public sealed record WatcherCliResult
{
    public required int ExitCode { get; init; }

    public string Stdout { get; init; } = string.Empty;

    public string Stderr { get; init; } = string.Empty;
}
