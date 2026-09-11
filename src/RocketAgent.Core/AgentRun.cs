namespace RocketAgent.Core;

/// <summary>One row of <c>agent_runs</c> — what <c>list_runs</c> and <c>get_run</c> hand back
/// (SPEC §4, §11).</summary>
public sealed record AgentRun
{
    public required long Id { get; init; }

    public required string SubjectId { get; init; }

    /// <summary>Category name or <c>unclassified</c>.</summary>
    public required string Category { get; init; }

    /// <summary><c>null</c> for <c>unclassified</c>.</summary>
    public string? Mode { get; init; }

    public required RunStatus Status { get; init; }

    public string? Report { get; init; }

    /// <summary>
    /// When the row was written — the moment the subject entered the queue (SPEC §4, §10).
    ///
    /// Named for what it is. It used to be called <c>StartedAt</c>, and that one word made the
    /// database answer "the average run takes 25 minutes, the longest 52" where the log said 15
    /// to 28 seconds: the queue is drained one run at a time, so the difference to
    /// <see cref="FinishedAt"/> was mostly the wait of everything in front (docs/bugs/14).
    /// </summary>
    public required DateTimeOffset QueuedAt { get; init; }

    /// <summary>
    /// When the classifier actually began, and <see langword="null"/> while the run is still
    /// <see cref="RunStatus.Pending"/> — as it also is for every run recorded before the column
    /// existed. Never filled in from <see cref="QueuedAt"/>: the moment was not recorded, and a
    /// guess here is the very number this column exists to stop reporting.
    /// </summary>
    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>
    /// How long the run actually took, or <see langword="null"/> when either end is missing.
    /// The question the database could not answer before (docs/bugs/14).
    /// </summary>
    public TimeSpan? Duration =>
        StartedAt is { } from && FinishedAt is { } to ? to - from : null;
}
