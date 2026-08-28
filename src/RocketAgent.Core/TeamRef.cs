namespace RocketAgent.Core;

/// <summary>
/// One element of <c>teams.list</c> (SPEC §5, §12.21). Both identifiers are kept, and that is
/// the point of the type: what a team mention carries is the team's <c>_id</c>, never the id of
/// its main room, and on the measured team the two differ in the last character alone
/// (<c>66fd290720e97bbc2a5fba39</c> against <c>66fd290720e97bbc2a5fba3f</c>). A comparison that
/// takes one for the other, or that stops before the last character, is green and wrong.
/// </summary>
public sealed record TeamRef
{
    /// <summary><c>_id</c> of the team — the value that lands in <c>mentions[]._id</c> (SPEC §12.21).</summary>
    public required string Id { get; init; }

    /// <summary>
    /// <c>roomId</c> — the team's main room. Never compared against a mention; it is here so the
    /// difference between the two ids is visible in the type instead of being folded away.
    /// </summary>
    public required string RoomId { get; init; }

    /// <summary>
    /// <c>name</c>. For the log only: the mark is decided by <c>_id</c>, and a name is exactly
    /// the piece of text SPEC §9 forbids deciding on.
    /// </summary>
    public string? Name { get; init; }
}
