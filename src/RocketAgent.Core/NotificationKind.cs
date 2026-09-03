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
    /// A finished run of SPEC §10 — <c>execute</c> did the work, <c>notify</c> had none to do
    /// and both end <c>done</c>. Which of the two it was is a difference the reader cannot act
    /// on, so they share a title.
    /// </summary>
    AgentDone,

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
