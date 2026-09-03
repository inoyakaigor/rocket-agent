namespace RocketAgent.Core;

/// <summary>
/// The Linux branch of SPEC §2: <c>notify-send</c>. It is the one tool of the three that may
/// simply not be installed, which is why SPEC §2 spells out that its absence is a log line and
/// not a refusal.
/// </summary>
public sealed class NotifySendToast : IToastCommand
{
    public const string Executable = "notify-send";

    /// <summary>
    /// <c>notify-send &lt;title&gt; &lt;body&gt;</c> — the room and the gist, the same pair the
    /// other two systems show (SPEC §2).
    ///
    /// <c>--</c> stands between the options and the two texts: a room whose name starts with a
    /// dash would otherwise be read as an option and the toast refused.
    /// </summary>
    public ExternalCommand For(Notification notification) => new()
    {
        FileName = Executable,
        Arguments = ["--", notification.Room, notification.Text],
    };
}
