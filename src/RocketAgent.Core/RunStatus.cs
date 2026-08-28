namespace RocketAgent.Core;

/// <summary>The five statuses of <c>agent_runs</c> — no more and no fewer (SPEC §4).</summary>
public enum RunStatus
{
    Pending,
    Running,
    Done,
    Failed,

    /// <summary>Mode <c>ask</c> or an unrecognised category — something is waited from the human.</summary>
    WaitingUser,
}
