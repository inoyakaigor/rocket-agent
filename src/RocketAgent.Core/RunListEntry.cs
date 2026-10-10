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

    /// <summary>When it ended, or <c>null</c> while it has not.</summary>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>
    /// How long it actually ran, or <c>null</c> when it has not finished or predates the column
    /// (<c>docs/bugs/14</c>).
    ///
    /// This used to be unanswerable. The table carried one moment named <c>started_at</c> that
    /// was stamped at queueing, so the arithmetic against <c>finished_at</c> gave "25 minutes on
    /// average, 52 at worst" where the log said 15 to 28 seconds — the queue is drained one run
    /// at a time and the difference was the wait of everything in front.
    /// </summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>The room as the human knows it, or <c>null</c> when the subject is not in the cache.</summary>
    public string? Room { get; init; }

    /// <summary>
    /// Who wrote the message. <c>null</c> for a summary run, which is about a room and not about
    /// anybody in particular (SPEC §10), and for a subject the cache does not hold.
    /// </summary>
    public string? Author { get; init; }

    /// <summary>The first line of what was written — enough to recognise the message by.</summary>
    public string? Gist { get; init; }

    /// <summary>
    /// Where the message is, as a link into the web client (docs/bugs/35). Without it the person
    /// reading the list has the room and the first line and has to go find the thing by hand —
    /// which is what the list exists to save them.
    ///
    /// Null when the cache cannot say: a summary run over a room rather than a message, or a
    /// room it never downloaded. Never a guess.
    /// </summary>
    public string? Link { get; init; }
}
