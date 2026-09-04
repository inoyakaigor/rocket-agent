namespace RocketAgent.Core;

/// <summary>
/// What <see cref="RoomMarkup.Apply"/> did. A refusal and a change, told apart by which of the
/// two fields is set — and never by an empty answer, which SPEC §11 does not allow a caller to
/// mistake for success.
///
/// Neither field is a rendered result: the watcher's command puts the line on stdout with an
/// exit code, the MCP tool sends it back as a tool error or a report, and the wording of that
/// belongs to each surface. What belongs here is which of the two happened.
/// </summary>
public sealed record RoomMarkupResult
{
    /// <summary>Why nothing was changed, or <c>null</c> when something was.</summary>
    public string? Refusal { get; private init; }

    /// <summary>The row as it now stands, or <c>null</c> on a refusal.</summary>
    public Room? Room { get; private init; }

    /// <summary>
    /// The change in one line, for the log and for the answer. Empty on a refusal, because a
    /// refusal has its own words and they are in <see cref="Refusal"/>.
    /// </summary>
    public string Line { get; private init; } = string.Empty;

    public bool Changed => Refusal is null;

    public static RoomMarkupResult Refused(string reason) => new() { Refusal = reason };

    public static RoomMarkupResult Applied(Room room, string line) =>
        new() { Room = room, Line = line };
}
