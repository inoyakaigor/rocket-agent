namespace RocketAgent.Core;

/// <summary>
/// One <c>rooms.get</c> answer, both of its arrays. <c>remove[]</c> is load-bearing and not
/// decorative: it is the only place the "the room disappeared" fact comes from, and without it
/// <c>accessible</c> would be irreversible — the flag lives in the database, so a room that
/// caught three refusals would go silent forever and a restart would not help (SPEC §4).
/// </summary>
public sealed record RoomsDelta
{
    /// <summary><c>update[]</c> — the rooms that changed since <c>updatedSince</c>.</summary>
    public required IReadOnlyList<RoomInfo> Update { get; init; }

    /// <summary>
    /// Ids out of <c>remove[]</c>. Only the id is kept: the published schema types these
    /// elements as a bare object, and nothing else about a room we no longer see is of use.
    /// </summary>
    public required IReadOnlyList<string> Removed { get; init; }
}
