namespace RocketAgent.Core;

/// <summary>
/// Freshness of one room: <c>as_of</c>, <c>source</c> and the bounds of guaranteed coverage
/// (SPEC §6, §11). Carried per room and never per answer, because an answer spanning several
/// rooms has no single <c>as_of</c> and pretending otherwise lies about the stalest of them.
/// </summary>
public sealed record RoomFreshness
{
    public required string RoomId { get; init; }

    /// <summary>When this room was last checked against the server.</summary>
    public DateTimeOffset? AsOf { get; init; }

    public required TranscriptSource Source { get; init; }

    /// <summary><c>synced_from</c> — the lower bound of guaranteed coverage.</summary>
    public DateTimeOffset? CoverageFrom { get; init; }

    /// <summary><c>MAX(ts)</c> of the room in cache — the upper bound.</summary>
    public DateTimeOffset? CoverageTo { get; init; }
}
