namespace RocketAgent.Core;

/// <summary>
/// A read of one room. Carries <c>as_of</c>, <c>source</c> and the bounds of guaranteed
/// coverage, so neither staleness nor an uncovered range can be invisible (SPEC §6, §11).
/// </summary>
public sealed record RoomTranscript
{
    public required string RoomId { get; init; }

    /// <summary>
    /// Display name of the room — what goes into the transcript header, because it is the only
    /// name the human knows (SPEC §4, §11).
    /// </summary>
    public string? RoomName { get; init; }

    /// <summary>
    /// Kind of the room, printed next to the name in the header (SPEC §11). Nullable rather than
    /// defaulted: <c>d</c> is the first enum value, and a header claiming a direct message for
    /// every transcript nobody filled in would be a silent lie.
    /// </summary>
    public RoomKind? Kind { get; init; }

    public required IReadOnlyList<CachedMessage> Messages { get; init; }

    /// <summary>When this room was last checked against the server.</summary>
    public DateTimeOffset? AsOf { get; init; }

    public required TranscriptSource Source { get; init; }

    /// <summary><c>synced_from</c> — the lower bound of guaranteed coverage.</summary>
    public DateTimeOffset? CoverageFrom { get; init; }

    /// <summary><c>MAX(ts)</c> of the room in cache — the upper bound.</summary>
    public DateTimeOffset? CoverageTo { get; init; }
}
