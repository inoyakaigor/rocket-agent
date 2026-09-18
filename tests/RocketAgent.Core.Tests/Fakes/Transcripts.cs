namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// Transcripts the output tests render, and the reader that parses one back. The parse is the
/// point of the format: SPEC §11 keeps messages out of a table precisely so a multi-line body
/// survives, and a format that claims to be unambiguous has to be readable back.
/// </summary>
internal static class Transcripts
{
    public const string RoomId = "room-crm-frontend";

    public const string RoomName = "CRM-Frontend";

    /// <summary>SPEC §12.19's measured moment — the instant the fixtures hang on.</summary>
    public static readonly DateTimeOffset AsOf = new(2026, 8, 15, 16, 9, 24, 337, TimeSpan.Zero);

    public static readonly DateTimeOffset CoverageFrom = new(2026, 5, 18, 7, 16, 54, 0, TimeSpan.Zero);

    public static RoomTranscript Of(params CachedMessage[] messages) => new()
    {
        RoomId = RoomId,
        RoomName = RoomName,
        Kind = RoomKind.PrivateGroup,
        Messages = messages,
        AsOf = AsOf,
        Source = TranscriptSource.Server,
        CoverageFrom = CoverageFrom,
        CoverageTo = messages.Length == 0 ? null : messages[^1].Ts,
    };

    public static CachedMessage Message(
        string id,
        string text,
        string author = "i.zviagintsev",
        DateTimeOffset? ts = null,
        string? raw = null,
        MentionsMeState mentionsMe = MentionsMeState.None) => new()
        {
            Id = id,
            RoomId = RoomId,
            Author = author,
            Ts = ts ?? AsOf.AddMinutes(-5),
            UpdatedAt = ts ?? AsOf.AddMinutes(-5),
            Text = text,
            MentionsMe = mentionsMe,

            // The server response is normally beside the point here, but reactions live in it and
            // nowhere else (docs/bugs/20), so a test that renders them passes its own.
            Raw = raw ?? $$"""{"_id":"{{id}}"}""",
        };

    /// <summary>
    /// Reads a rendered transcript back into bodies by message id. Records are separated by an
    /// empty line, a record starts with its metadata line carrying <c>id=</c>, and the body is
    /// everything under it with the two-space indent removed.
    /// </summary>
    public static Dictionary<string, string> Parse(string text)
    {
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var block in Blocks(text))
        {
            var id = IdOf(block[0]);
            if (id is null)
            {
                continue;
            }

            bodies[id] = string.Join(
                "\n",
                block.Skip(1).Select(line =>
                    line.StartsWith(OutputFormat.BodyIndent, StringComparison.Ordinal)
                        ? line[OutputFormat.BodyIndent.Length..]
                        : line));
        }

        return bodies;
    }

    /// <summary>Every line of a rendered answer, with the line ending normalised away.</summary>
    public static string[] Lines(string text) =>
        text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    /// <summary>The header lines of the transcript — the ones SPEC §11 marks with <c>#</c>.</summary>
    public static string[] Header(string text) =>
        Lines(text).TakeWhile(line => line.StartsWith('#')).ToArray();

    /// <summary>The <c>id=</c> of a metadata line, or <c>null</c> when the line carries none.</summary>
    public static string? IdOf(string line)
    {
        const string marker = "id=";
        var at = line.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        var value = line[(at + marker.Length)..];
        var end = value.IndexOfAny([' ', '\t']);
        return end < 0 ? value : value[..end];
    }

    private static IEnumerable<string[]> Blocks(string text)
    {
        var block = new List<string>();

        foreach (var line in Lines(text).SkipWhile(line => line.StartsWith('#')))
        {
            if (line.Length == 0)
            {
                if (block.Count > 0)
                {
                    yield return block.ToArray();
                    block = [];
                }

                continue;
            }

            block.Add(line);
        }

        if (block.Count > 0)
        {
            yield return block.ToArray();
        }
    }
}
