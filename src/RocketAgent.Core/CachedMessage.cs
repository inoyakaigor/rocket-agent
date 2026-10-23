namespace RocketAgent.Core;

/// <summary>One row of the <c>messages</c> table (SPEC §4).</summary>
public sealed record CachedMessage
{
    private readonly string? _quote;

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

    /// <summary>
    /// Server response for this message, verbatim JSON (SPEC §4). Kept because <c>mentions[]</c>
    /// and <c>replies[]</c> have no column of their own, and read by <see cref="MentionsMe"/>
    /// and by the attachment walk of §8.
    ///
    /// It never leaves the client, though. None of the eight operations of §11 needs it, and it
    /// is the whole server response including the markdown parse tree: measured live, one day of
    /// one room spent 42712 of the 67779 characters of the answer on this field alone — eleven
    /// times the message text it was shipped beside. The MCP surface therefore drops it on the
    /// way out, in the one place that serialises an answer (see <c>McpJson</c>).
    /// </summary>
    public required string Raw { get; init; }

    /// <summary>
    /// The reactions of this message, rendered (docs/bugs/20): <c>✅ o.popov, 👍 j.gordienko</c>.
    /// <c>null</c> when nobody reacted.
    ///
    /// Derived rather than stored, like <see cref="AgentRun.Duration"/>: §4 gives reactions no
    /// column, the answer is in <see cref="Raw"/> verbatim, and a reaction moves
    /// <c>_updatedAt</c> so the row is rewritten whole when one arrives.
    ///
    /// It lives on the row rather than in the renderer because the two surfaces of §11 do not
    /// share one. The transcript goes out through <see cref="OutputFormat"/>; the MCP answer is
    /// this record serialised, with <see cref="Raw"/> deliberately stripped — so reactions put
    /// in the renderer alone reached the CLI and left the agent, the caller this was built for,
    /// seeing nothing at all. That is exactly what happened.
    /// </summary>
    public string? Reactions => MessageReactions.Of(Raw);

    /// <summary>
    /// The attachments of this message — identifier, name and size (docs/bugs/37).
    /// <c>null</c> when it carries none.
    ///
    /// On the row for the reason <see cref="Reactions"/> gives, and here it decides whether an
    /// operation works at all: <c>get_file</c> takes an attachment id, and until this field
    /// existed nothing in a message said what that id was. Measured 23 October — an agent asked
    /// for a screencast with the only id it had, the message's own, and was told the attachment
    /// is not in the cache. It was in the cache, downloaded, under an id it had no way to learn.
    /// </summary>
    public string? Files => MessageFiles.Of(Raw);

    /// <summary>
    /// What this message quotes — the author, the moment and the text of the message it forwards
    /// (docs/bugs/24). <c>null</c> when it quotes nothing.
    ///
    /// On the row for the same reason as <see cref="Reactions"/>: the two surfaces of §11 share
    /// no renderer, and a forward whose whole body is <c>[ ](…?msg=…)</c> reached both of them
    /// as an empty line.
    ///
    /// Settable, unlike <see cref="Reactions"/>, and that is not a convenience: the row
    /// <c>resolve_message</c> hands the renderer is assembled from an answer rather than read
    /// from the table, and it has no <see cref="Raw"/> to derive anything from (SPEC §7). Given
    /// nothing, the property still answers off <see cref="Raw"/>, so every row that came out of
    /// the cache behaves as before.
    /// </summary>
    public string? Quote
    {
        get => _quote ?? MessageQuote.Of(Raw);
        init => _quote = value;
    }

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
