namespace RocketAgent.Core;

/// <summary>One row of the <c>messages</c> table (SPEC §4).</summary>
public sealed record CachedMessage
{
    public required string Id { get; init; }

    public required string RoomId { get; init; }

    /// <summary>Id of the thread root; <c>null</c> for root messages.</summary>
    public string? Tmid { get; init; }

    public required string Author { get; init; }

    public required DateTimeOffset Ts { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }

    public string? Text { get; init; }

    /// <summary>
    /// Three states in one integer column, not a flag (SPEC §9, step 4): <c>@all</c> and
    /// <c>@here</c> concern the user without being addressed to him.
    /// </summary>
    public MentionsMeState MentionsMe { get; init; }

    /// <summary>
    /// Flag, never a row deletion: the server never returns the text of a deleted
    /// message, so the row is the only place it survives (SPEC §4, §6).
    /// </summary>
    public bool Deleted { get; init; }

    /// <summary>Server response for this message, verbatim JSON (SPEC §4).</summary>
    public required string Raw { get; init; }

    /// <summary>
    /// The row as it is written from a server response — the same mapping for the delta and
    /// for the backwards walk. <c>ts</c> is copied as is, so an edit does not move it and
    /// neither sorting nor coverage drift (SPEC §6).
    /// </summary>
    public static CachedMessage From(ServerMessage message) => new()
    {
        Id = message.Id,
        RoomId = message.RoomId,
        Tmid = message.Tmid,
        Author = message.Author,
        Ts = message.Ts,
        UpdatedAt = message.UpdatedAt,
        Text = message.Text,
        Raw = message.Raw,
    };
}
