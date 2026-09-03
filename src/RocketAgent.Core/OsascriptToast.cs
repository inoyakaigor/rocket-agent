namespace RocketAgent.Core;

/// <summary>
/// The macOS branch of SPEC §2: <c>osascript -e 'display notification …'</c>.
/// </summary>
public sealed class OsascriptToast : IToastCommand
{
    public const string Executable = "osascript";

    /// <summary>
    /// The room is the title and the gist is the body, as on the other two systems: SPEC §2
    /// gives the toast both, and a notification carrying only a title says a thing happened
    /// somewhere.
    ///
    /// The script is one argument and the two strings are quoted into it, so nothing has to be
    /// escaped for a shell — <c>osascript</c> is started directly and there is no shell in the
    /// way. What does have to be escaped is AppleScript's own string syntax.
    /// </summary>
    public ExternalCommand For(Notification notification) => new()
    {
        FileName = Executable,
        Arguments =
        [
            "-e",
            $"display notification {Quoted(notification.Text)} with title {Quoted(notification.Room)}",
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
