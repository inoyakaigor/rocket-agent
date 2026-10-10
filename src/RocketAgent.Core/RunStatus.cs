namespace RocketAgent.Core;

/// <summary>The six statuses of <c>agent_runs</c> — no more and no fewer (SPEC §4).</summary>
public enum RunStatus
{
    Pending,
    Running,
    Done,
    Failed,

    /// <summary>Mode <c>ask</c> or an unrecognised category — something is waited from the human.</summary>
    WaitingUser,

    /// <summary>
    /// The human dealt with it (docs/bugs/34). The only status this client never writes by
    /// itself: every other one is a step of SPEC §10, and this one is a person saying the run
    /// needs nothing more.
    ///
    /// Its own status and not <see cref="Done"/>, because the two are not the same fact. Done
    /// means the executor finished; closed means somebody looked and there is nothing left —
    /// often because the work had already been done in the chat itself, by hand, before the
    /// watcher ever raised the run.
    /// </summary>
    Closed,
}
