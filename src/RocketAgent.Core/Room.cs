namespace RocketAgent.Core;

/// <summary>One row of the <c>rooms</c> table (SPEC §4).</summary>
public sealed record Room
{
    public required string Id { get; init; }

    public required RoomKind Kind { get; init; }

    /// <summary>Slug from <c>rooms.get</c>.</summary>
    public string? Name { get; init; }

    /// <summary>Display name — the only name the human knows (SPEC §4, §12.18).</summary>
    public string? Fname { get; init; }

    /// <summary>
    /// What a header calls this room: the display name, falling back to the slug (SPEC §11).
    /// Its own member because three read paths make the same choice, and a fourth spelling of
    /// it is how one of them ends up printing an identifier at a person.
    /// </summary>
    public string? DisplayName => Fname ?? Name;

    /// <summary><c>_updatedAt</c> of the room from <c>rooms.get</c>.</summary>
    public DateTimeOffset? ServerUpdatedAt { get; init; }

    /// <summary>
    /// Lower bound of guaranteed coverage and the backfill cursor.
    /// <c>null</c> means the walk has not started. Never <c>MIN(ts)</c> (SPEC §4).
    /// </summary>
    public DateTimeOffset? SyncedFrom { get; init; }

    /// <summary>Watermark of the UPDATED chain, whole milliseconds (SPEC §4, §6).</summary>
    public long SyncedUpdatesMs { get; init; }

    /// <summary>Watermark of the DELETED chain, whole milliseconds (SPEC §4, §6).</summary>
    public long SyncedDeletesMs { get; init; }

    /// <summary>When the server was last asked about this room.</summary>
    public DateTimeOffset? CheckedAt { get; init; }

    public RoomDepth Depth { get; init; } = RoomDepth.Unset;

    public RoomAttention Attention { get; init; } = RoomAttention.Mentions;

    public bool BackfillDone { get; init; }

    public bool Accessible { get; init; } = true;
}
