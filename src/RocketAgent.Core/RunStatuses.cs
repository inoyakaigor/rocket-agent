namespace RocketAgent.Core;

/// <summary>
/// Maps <see cref="RunStatus"/> onto the text <c>agent_runs.status</c> stores, and back
/// (SPEC §4). The same map serves the <c>status</c> filter of <c>list_runs</c> (SPEC §11): the
/// caller filters by the spelling it reads in the answer, so the two have to come from one
/// place — <c>waiting_user</c> written by the row and <c>WaitingUser</c> expected by the filter
/// would be a narrowing that silently matches nothing.
/// </summary>
public static class RunStatuses
{
    /// <summary>The six statuses of SPEC §4 and no seventh, so the mapping is total and explicit.</summary>
    public static string ToRaw(RunStatus status) => status switch
    {
        RunStatus.Pending => "pending",
        RunStatus.Running => "running",
        RunStatus.Done => "done",
        RunStatus.Failed => "failed",
        RunStatus.WaitingUser => "waiting_user",
        RunStatus.Closed => "closed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "unknown run status"),
    };

    public static bool TryParse(string status, out RunStatus parsed)
    {
        switch (status)
        {
            case "pending":
                parsed = RunStatus.Pending;
                return true;
            case "running":
                parsed = RunStatus.Running;
                return true;
            case "done":
                parsed = RunStatus.Done;
                return true;
            case "failed":
                parsed = RunStatus.Failed;
                return true;
            case "waiting_user":
                parsed = RunStatus.WaitingUser;
                return true;
            case "closed":
                parsed = RunStatus.Closed;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}
