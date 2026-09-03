namespace RocketAgent.Core;

/// <summary>
/// One toast, as the system tool of SPEC §2 will show it: the room it is about and the gist of
/// what happened. Two fields and no third — the toast is a signal, not a report; the report is
/// <c>get_run</c> (SPEC §11).
///
/// The room is named the way the human knows it (<c>fname</c>, else <c>name</c>, SPEC §4), and
/// nothing here is assembled out of a request: the token may not reach a log line (SPEC §2), and
/// a toast is a line on the screen of a machine other people can be looking at.
/// </summary>
public sealed record Notification
{
    /// <summary>
    /// How much of the gist a toast carries. The toast is a signal (SPEC §2): every one of the
    /// three tools cuts a long body itself, at a length of its own, and a report cut at three
    /// different places on three systems is worse than one cut here.
    /// </summary>
    private const int GistLimit = 200;

    /// <summary>The room, as the human knows it.</summary>
    public required string Room { get; init; }

    /// <summary>What happened, in one line.</summary>
    public required string Text { get; init; }

    /// <summary>
    /// A toast about one room. The two callers of SPEC §9 (step 5) and SPEC §10 hand over very
    /// different texts — a message somebody wrote and a report an agent wrote — and both are
    /// cut to one line here, so the rule cannot differ between them.
    /// </summary>
    public static Notification About(Room room, string? gist) => new()
    {
        // SPEC §4: fname is the only name the client shows, so it is the one the reader
        // recognises; the id is the last resort and not a name at all.
        Room = room.Fname ?? room.Name ?? room.Id,
        Text = Gist(gist),
    };

    /// <summary>
    /// The first line of what happened, cut to <see cref="GistLimit"/>. A multi-line report on a
    /// toast is a wall the human has to read to find out whether it concerns him.
    /// </summary>
    private static string Gist(string? text)
    {
        var line = (text ?? string.Empty).ReplaceLineEndings("\n").Split('\n')
            .FirstOrDefault(part => part.Trim().Length > 0)?.Trim()
            ?? string.Empty;

        return line.Length <= GistLimit ? line : $"{line[..GistLimit]}…";
    }
}
