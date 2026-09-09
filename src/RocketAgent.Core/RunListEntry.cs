namespace RocketAgent.Core;

/// <summary>
/// One line of <c>list_runs</c> (SPEC §11), as a person reads it: who wrote, where, about what,
/// and how it ended.
///
/// The row in <c>agent_runs</c> holds none of that — it holds a subject id (SPEC §4), which is a
/// message id for a personal run and a room id for a summary one. Shown five such lines, the
/// only honest reaction is that the identifiers say nothing. Everything below the id is joined
/// out of the cache the run already points into.
/// </summary>
public sealed record RunListEntry
{
    public required long Id { get; init; }

    /// <summary>The raw subject of SPEC §4 — kept, because it is what <c>get_run</c> is asked with.</summary>
    public required string Subject { get; init; }

    public required string Category { get; init; }

    public string? Mode { get; init; }

    public required RunStatus Status { get; init; }

    /// <summary>
    /// When it ended, or <c>null</c> while it has not. Deliberately not <c>started_at</c>: that
    /// column is stamped when the run is queued rather than when it starts, so it reads as hours
    /// of work that were hours of waiting (see <c>docs/bugs/14</c>).
    /// </summary>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>The room as the human knows it, or <c>null</c> when the subject is not in the cache.</summary>
    public string? Room { get; init; }

    /// <summary>
    /// Who wrote the message. <c>null</c> for a summary run, which is about a room and not about
    /// anybody in particular (SPEC §10), and for a subject the cache does not hold.
    /// </summary>
    public string? Author { get; init; }

    /// <summary>The first line of what was written — enough to recognise the message by.</summary>
    public string? Gist { get; init; }
}
