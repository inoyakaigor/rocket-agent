namespace RocketAgent.Core;

/// <summary>
/// The macOS branch of SPEC §2: <c>osascript -e 'display notification …'</c>.
/// </summary>
public sealed class OsascriptToast : IToastCommand
{
    public const string Executable = "osascript";

    /// <summary>
    /// The kind is the title, the room is the subtitle and the gist is the body, which is the
    /// same three-part toast the other two systems show (SPEC §2). <c>display notification</c>
    /// has exactly these three slots, so nothing has to share a line here.
    ///
    /// The script is one argument and the three strings are quoted into it, so nothing has to be
    /// escaped for a shell — <c>osascript</c> is started directly and there is no shell in the
    /// way. What does have to be escaped is AppleScript's own string syntax.
    /// </summary>
    public ExternalCommand For(Notification notification) => new()
    {
        FileName = Executable,
        Arguments =
        [
            "-e",
            $"display notification {Quoted(notification.Text)} "
                + $"with title {Quoted(notification.Title)} "
                + $"subtitle {Quoted(notification.Room)}",
        ],
    };

    /// <summary>
    /// An AppleScript string literal. A message text is somebody else's writing and may hold a
    /// quote or a backslash; unescaped, either one ends the literal early and turns the rest of
    /// the message into script.
    /// </summary>
    private static string Quoted(string text) =>
        $"\"{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
}
