namespace RocketAgent.Core;

/// <summary>
/// What raised the toast (SPEC §2). The kind is carried instead of a ready title and a ready
/// picture, because a producer that composed either would be a producer that has to be kept in
/// step with the other two — and the three system tools would then each phrase the same event
/// their own way.
///
/// The four are the occasions SPEC §9 and §10 actually raise a toast on. A summary run raises
/// none at all (SPEC §10), so there is no kind for one: an unreachable member is a title nobody
/// can ever read and a picture nobody can ever see.
/// </summary>
public enum NotificationKind
{
    /// <summary>
    /// Step 5 of SPEC §9 — a new message that concerns the user personally. The only kind a
    /// person wrote, and the only one that keeps the product icon.
    /// </summary>
    Message,

    /// <summary>
    /// A run of SPEC §10 that <b>did</b> the work — mode <c>execute</c>, ended <c>done</c>.
    /// </summary>
    AgentDone,

    /// <summary>
    /// A run that ended <c>done</c> having started no executor at all — mode <c>notify</c>
    /// (SPEC §10; docs/bugs/30).
    ///
    /// It used to share a title with the one above, on the argument that «which of the two it
    /// was is a difference the reader cannot act on». Measured and wrong: four toasts in one day
    /// said «Агент выполнил» over four <c>notice/notify</c> runs, where the agent read the
    /// message, named a category and stopped. The reader cannot act on the difference, but the
    /// title claimed work that never happened — and since docs/bugs/22 left <c>execute</c> out of
    /// the default, <em>every</em> such toast is this case.
    /// </summary>
    AgentNoticed,

    /// <summary>
    /// A run that ended <see cref="RunStatus.WaitingUser"/> — mode <c>ask</c> or a category
    /// outside <c>settings.ini</c> (SPEC §10). The only kind that is a request rather than a
    /// report, which is why it does not share a title with the one above it.
    /// </summary>
    AgentWaitingUser,

    /// <summary>
    /// A run that ended <see cref="RunStatus.Failed"/> (SPEC §10). Told apart from a finished
    /// one on the title line, because a failure wearing the title of a finished run is a message
    /// the human stops looking at.
    /// </summary>
    AgentFailed,
}
