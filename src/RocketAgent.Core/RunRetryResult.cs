namespace RocketAgent.Core;

/// <summary>
/// What <c>retry_run</c> did (SPEC §11) — one of two things, and never a third: it queued the
/// subject again, or it found the subject already waiting and left the queue alone.
///
/// Both are a success. "Already in the queue" is the whole safeguard against a caller that
/// retries the same run fifty times, so it must not read as a failure — a caller that took it
/// for one would go looking for another way to do what has already been done.
/// </summary>
public sealed record RunRetryResult
{
    /// <summary>Whether a new row was written, as opposed to one already standing in the queue.</summary>
    public required bool Queued { get; init; }

    /// <summary>
    /// The run the answer is about, named the way <c>list_runs</c> names one (SPEC §11): the
    /// new <c>pending</c> row when something was queued, the row already waiting when nothing
    /// was. Either way it is the run the watcher is going to carry out.
    /// </summary>
    public required RunListEntry Run { get; init; }

    /// <summary>
    /// What happened, in one line, for the human who asked. The wording lives here rather than
    /// on each surface for the reason <c>RoomMarkup</c> keeps its own: two spellings of one
    /// outcome are two places to disagree about what the operation did.
    /// </summary>
    public required string Line { get; init; }
}
