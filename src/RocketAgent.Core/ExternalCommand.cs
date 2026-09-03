namespace RocketAgent.Core;

/// <summary>
/// A command line the client would start — the executable and its arguments, kept apart so no
/// quoting rule has to be invented and so a test can read the arguments back one by one.
///
/// Used by the two toast tools that are external commands (SPEC §2) and by the three autostart
/// managers (SPEC §2, §11).
/// </summary>
public sealed record ExternalCommand
{
    public required string FileName { get; init; }

    public required IReadOnlyList<string> Arguments { get; init; }
}
