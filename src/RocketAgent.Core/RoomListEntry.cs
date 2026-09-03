namespace RocketAgent.Core;

/// <summary>
/// One line of <c>list_rooms</c>: the triage fields plus coverage and the number of messages
/// <b>in cache</b> (SPEC §11).
/// </summary>
public sealed record RoomListEntry
{
    public required string RoomId { get; init; }

    /// <summary>
    /// What the room is addressed by (SPEC §4): the channel slug, or — for a direct message —
    /// the counterpart's login, which is also what their messages are signed with.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// What the room is called: the display name, or the counterpart's human name. Both are
    /// shown, because a person is looked for by either (SPEC §4, §11).
    /// </summary>
    public required string Fname { get; init; }

    public required RoomKind Kind { get; init; }

    public required RoomDepth Depth { get; init; }

    public required RoomAttention Attention { get; init; }

    /// <summary><c>synced_from</c> (SPEC §4, §6).</summary>
    public DateTimeOffset? CoverageFrom { get; init; }

    /// <summary><c>MAX(ts)</c> of the room (SPEC §4, §6).</summary>
    public DateTimeOffset? CoverageTo { get; init; }

    public required int CachedMessages { get; init; }
}
