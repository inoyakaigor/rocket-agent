namespace RocketAgent.Core;

/// <summary>
/// The answer of <c>search_messages</c> (SPEC §11). Freshness comes one entry per room the
/// hits came from: a search walks many rooms, and a single <c>as_of</c> for such an answer
/// does not exist.
/// </summary>
public sealed record SearchResult
{
    public required IReadOnlyList<CachedMessage> Messages { get; init; }

    /// <summary>One entry per room touched by the answer, in no promised order.</summary>
    public required IReadOnlyList<RoomFreshness> Rooms { get; init; }
}
