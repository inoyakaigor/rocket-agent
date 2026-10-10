namespace RocketAgent.Core;

/// <summary>
/// What <c>close_run</c> did (SPEC §11; docs/bugs/34) — one of two things, and never a third: it
/// closed the run, or it found it already closed and wrote nothing.
///
/// Both are a success, for the reason <see cref="RunRetryResult"/> gives: repeating the call has
/// to cost nothing, and a caller that read "already closed" as a failure would go looking for
/// another way to do what is already done.
/// </summary>
public sealed record RunCloseResult
{
    /// <summary>Whether this call is the one that closed it.</summary>
    public required bool Closed { get; init; }

    /// <summary>The run as <c>list_runs</c> names one, in the state it is in now.</summary>
    public required RunListEntry Run { get; init; }

    /// <summary>
    /// What happened, in one line, for the human who asked — kept here and not on each surface,
    /// so the two cannot disagree about what the operation did.
    /// </summary>
    public required string Line { get; init; }
}
