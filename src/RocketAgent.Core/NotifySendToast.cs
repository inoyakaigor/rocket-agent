namespace RocketAgent.Core;

/// <summary>
/// The Linux branch of SPEC §2: <c>notify-send</c>. It is the one tool of the three that may
/// simply not be installed, which is why SPEC §2 spells out that its absence is a log line and
/// not a refusal.
/// </summary>
public sealed class NotifySendToast : IToastCommand
{
    public const string Executable = "notify-send";

    private readonly string _iconPath;

    /// <param name="iconPath">
    /// The icon extracted out of the binary at startup (<see cref="IconAsset"/>). Taken in the
    /// constructor rather than read here, so this class composes a command line and nothing
    /// else — and so a composition root that forgot the icon does not compile.
    /// </param>
    public NotifySendToast(string iconPath) => _iconPath = iconPath;

    /// <summary>
    /// <c>notify-send -i &lt;icon&gt; -- &lt;title&gt; &lt;body&gt;</c> — the room and the gist,
    /// the same pair the other two systems show (SPEC §2), under the same picture Windows puts
    /// on its toast.
    ///
    /// The order is the command. <c>-i</c> has to stand before <c>--</c>: behind it the path
    /// would be shown as a third line of text, and without <c>-i</c> in front of it the path
    /// would be read as the title.
    ///
    /// <c>--</c> stands between the options and the two texts: a room whose name starts with a
    /// dash would otherwise be read as an option and the toast refused. Adding an option in
    /// front of it is not an occasion to drop it.
    /// </summary>
    public ExternalCommand For(Notification notification) => new()
    {
        FileName = Executable,
        Arguments = ["-i", _iconPath, "--", notification.Room, notification.Text],
    };
}
