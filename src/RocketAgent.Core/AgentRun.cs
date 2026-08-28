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

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }
}
