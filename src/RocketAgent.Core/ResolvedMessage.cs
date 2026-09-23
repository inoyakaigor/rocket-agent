namespace RocketAgent.Core;

/// <summary>
/// The answer of <c>resolve_message</c> (SPEC §7, §11). <see cref="Freshness"/> belongs to the
/// room the text was taken from, which for a quote is the room where the quote was published
/// and not the room the link points at.
/// </summary>
public sealed record ResolvedMessage
{
    /// <summary>The id that was asked for.</summary>
    public required string MessageId { get; init; }

    /// <summary>The room the text came from — the quoting room when <see cref="From"/> is a quote.</summary>
    public required string RoomId { get; init; }

    public required string Author { get; init; }

    public required DateTimeOffset Ts { get; init; }

    public string? Text { get; init; }

    /// <summary>
    /// What that message forwards, when it forwards something (docs/bugs/24). Carried on the
    /// answer because this operation builds its row out of these fields and has no <c>raw</c> to
    /// read — and a forward without it is the empty link it started as.
    /// </summary>
    public string? Quote { get; init; }

    public required ResolvedFrom From { get; init; }

    public required RoomFreshness Freshness { get; init; }
}
