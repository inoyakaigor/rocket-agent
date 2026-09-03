namespace RocketAgent.Core;

/// <summary>
/// The Linux branch of SPEC §2: <c>notify-send</c>. It is the one tool of the three that may
/// simply not be installed, which is why SPEC §2 spells out that its absence is a log line and
/// not a refusal.
/// </summary>
public sealed class NotifySendToast : IToastCommand
{
    public const string Executable = "notify-send";

    private readonly ToastPictures _pictures;

    /// <param name="pictures">
    /// The pictures extracted out of the binary at startup (<see cref="IconAsset"/>). Taken in
    /// the constructor rather than read here, so this class composes a command line and nothing
    /// else — and so a composition root that forgot them does not compile. Which one this toast
    /// gets is <see cref="ToastPictures.For"/> and not a decision made here: three tools each
    /// choosing would be three answers to "is this the agent writing".
    /// </param>
    public NotifySendToast(ToastPictures pictures) => _pictures = pictures;

    /// <summary>
    /// <c>notify-send -i &lt;картинка&gt; -- &lt;заголовок&gt; &lt;тело&gt;</c> — the kind on the
    /// summary line, the room and the gist under it, as on the other two systems (SPEC §2).
    ///
    /// The room shares the body with the gist because <c>notify-send</c> has two texts and the
    /// title took the first: of the two remaining, where it happened is what a reader needs
    /// before what was said, so it goes on the line above.
    ///
    /// The order is the command. <c>-i</c> has to stand before <c>--</c>: behind it the path
    /// would be shown as a third line of text, and without <c>-i</c> in front of it the path
    /// would be read as the summary.
    ///
    /// <c>--</c> stands between the options and the two texts: a body starting with a dash — a
    /// room named <c>-critical</c> opens one — would otherwise be read as an option and the
    /// toast refused. Adding an option in front of it is not an occasion to drop it.
    /// </summary>
    public ExternalCommand For(Notification notification) => new()
    {
        FileName = Executable,
        Arguments =
        [
            "-i",
            _pictures.For(notification.Kind),
            "--",
            notification.Title,
            $"{notification.Room}\n{notification.Text}",
        ],
    };
}
