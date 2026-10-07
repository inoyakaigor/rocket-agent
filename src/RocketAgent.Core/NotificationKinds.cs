namespace RocketAgent.Core;

/// <summary>
/// Maps <see cref="NotificationKind"/> onto the word <c>settings.ini</c> writes it as, and back
/// (SPEC §2, §3; docs/bugs/26).
///
/// The same shape <see cref="CategoryModes"/> has, and for the same reason: an unknown word in
/// the file is refused rather than skipped. A typo in a list of kinds would otherwise turn a
/// toast off silently, and a toast that is simply missing is indistinguishable from a message
/// that never arrived — which SPEC §2 already calls out as the thing to avoid.
/// </summary>
public static class NotificationKinds
{
    /// <summary>Every kind there is, which is also what the file means when it names them all.</summary>
    public static IReadOnlyList<NotificationKind> All { get; } =
    [
        NotificationKind.Message,
        NotificationKind.AgentDone,
        NotificationKind.AgentNoticed,
        NotificationKind.AgentWaitingUser,
        NotificationKind.AgentFailed,
    ];

    /// <summary>The text a kind is written as in <c>[watcher] notify_kinds</c>.</summary>
    public static string ToRaw(NotificationKind kind) => kind switch
    {
        NotificationKind.Message => "message",
        NotificationKind.AgentDone => "agent_done",
        NotificationKind.AgentNoticed => "agent_noticed",
        NotificationKind.AgentWaitingUser => "agent_waiting_user",
        NotificationKind.AgentFailed => "agent_failed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "no raw text for this kind"),
    };

    public static bool TryParse(string kind, out NotificationKind parsed)
    {
        switch (kind)
        {
            case "message":
                parsed = NotificationKind.Message;
                return true;
            case "agent_done":
                parsed = NotificationKind.AgentDone;
                return true;
            case "agent_noticed":
                parsed = NotificationKind.AgentNoticed;
                return true;
            case "agent_waiting_user":
                parsed = NotificationKind.AgentWaitingUser;
                return true;
            case "agent_failed":
                parsed = NotificationKind.AgentFailed;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}
