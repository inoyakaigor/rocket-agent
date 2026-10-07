namespace RocketAgent.Core;

/// <summary>
/// The two pictures a toast can be shown under, and the one place that decides which toast gets
/// which (SPEC §2).
///
/// One place and not three: the choice is a property of the notification and not of the system
/// showing it, so a tool that made it itself would be a tool that can disagree with the other
/// two about who wrote the message.
/// </summary>
public sealed record ToastPictures
{
    /// <summary>The product icon, extracted by <see cref="IconAsset"/> at startup.</summary>
    public required string IconPath { get; init; }

    /// <inheritdoc cref="IconAsset.MascotResourceName"/>
    public required string MascotPath { get; init; }

    /// <summary>
    /// The picture for one kind of toast. A message was written by a person and keeps the
    /// product icon; everything the agent raises carries the mascot, so that a report from the
    /// agent stops looking exactly like a message from a colleague.
    ///
    /// The three run endings share the mascot on purpose: the picture answers "who is writing"
    /// and the title answers "what happened" (<see cref="Notification.Title"/>), and a picture
    /// per ending would leave the reader decoding both at once.
    /// </summary>
    /// <summary>
    /// The picture for one toast: the face of whoever wrote it when there is one, else the
    /// fallback for its kind. One place again, because "avatar if we got it" is the same rule on
    /// all three systems (SPEC §2).
    /// </summary>
    public string For(Notification notification) =>
        notification.Picture ?? For(notification.Kind);

    /// <inheritdoc cref="For(Notification)"/>
    public string For(NotificationKind kind) => kind switch
    {
        NotificationKind.Message => IconPath,
        NotificationKind.AgentDone
            or NotificationKind.AgentNoticed
            or NotificationKind.AgentWaitingUser
            or NotificationKind.AgentFailed => MascotPath,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "no toast picture for this kind"),
    };

    /// <summary>
    /// Both pictures on disk, extracted if they are not there yet (SPEC §2). Asked for once at
    /// startup, by the composition root, so that a resource missing from the build refuses then
    /// and not at whatever hour the first mention arrives.
    /// </summary>
    public static async Task<ToastPictures> EnsureAsync(
        string appDataRoot,
        CancellationToken cancellationToken = default) =>
        new()
        {
            IconPath = await IconAsset.EnsureIconAsync(appDataRoot, cancellationToken),
            MascotPath = await IconAsset.EnsureMascotAsync(appDataRoot, cancellationToken),
        };
}
