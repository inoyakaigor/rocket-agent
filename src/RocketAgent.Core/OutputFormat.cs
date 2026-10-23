using System.Globalization;
using System.Text;

namespace RocketAgent.Core;

/// <summary>
/// The two output shapes of SPEC §11, and the choice between them is dictated by the shape of
/// the data: single-line homogeneous records become a table with the field names in the header
/// once; messages become a line-per-record transcript, because a body is multi-line and
/// unbounded and a table cell can only hold it by breaking the newlines or cutting the text —
/// damaging exactly the data the operation was called for.
/// </summary>
public static class OutputFormat
{
    /// <summary>Put where a body was cut by <c>message_max_chars</c> (SPEC §11).</summary>
    public const string BodyCutMark = "…[обрезано]";

    /// <summary>
    /// Put where a table cell was cut by <see cref="CellMaxChars"/>. Shorter than
    /// <see cref="BodyCutMark"/> on purpose: a table line is read across, and a word of
    /// apparatus per column would drown the data.
    /// </summary>
    public const string CellCutMark = "…";

    /// <summary>
    /// The widest a table cell may be. A column is padded to its widest value, so one room whose
    /// fname is a whole task title makes every other line 150 characters of spaces — measured on
    /// the live cache, that one room was most of a 55819-character answer.
    /// </summary>
    public const int CellMaxChars = 48;

    /// <summary>Indent of a message body — two spaces, which is what makes the parse unambiguous.</summary>
    public const string BodyIndent = "  ";

    /// <summary>
    /// Opens a line of what the message forwards (docs/bugs/24) — the sign every reader already
    /// knows for somebody else's words, repeated once per step down the chain. Written by
    /// <see cref="MessageQuote"/> and not here, because the depth is a property of the quote and
    /// not of the layout; what this file adds is the body indent, which keeps the record
    /// readable back as one record (SPEC §11).
    /// </summary>
    public const string QuoteMark = "> ";

    /// <summary>Stands in for a value the cache does not have — a bound never read, for instance.</summary>
    private const string Absent = "—";

    /// <summary>Between two columns of a table: spaces, never a border (SPEC §11).</summary>
    private const string ColumnGap = "  ";

    /// <summary>One line ending, everywhere — the caller reads the answer as bytes (SPEC §11).</summary>
    private const char Newline = '\n';

    /// <summary>
    /// <c>list_rooms</c> as a table: header once, columns aligned with spaces, no borders. Both
    /// names are columns of their own (SPEC §4): <c>name</c> is what the room is addressed by
    /// and what a personal chat's counterpart signs with, <c>fname</c> is what they are called.
    /// </summary>
    public static string Rooms(IReadOnlyList<RoomListEntry> rooms, WatcherSettings settings) =>
        Table(
            ["room_id", "name", "fname", "kind", "depth", "attention", "coverage_from", "coverage_to", "cached"],
            rooms.Select(room => new[]
            {
                room.RoomId,
                room.Name,

                // Empty means "the same as name", which is the case for most channels. Repeating
                // it would spend about fifty characters a line on nothing — and the ceiling that
                // pays for it is measured in whole rooms dropped off the end of the list.
                string.Equals(room.Fname, room.Name, StringComparison.Ordinal) ? string.Empty : room.Fname,

                // The raw t of rooms.get — the same letter the header of a transcript carries.
                RoomKinds.ToRaw(room.Kind),
                Lower(room.Depth),
                Lower(room.Attention),
                Moment(room.CoverageFrom),
                Moment(room.CoverageTo),
                room.CachedMessages.ToString(CultureInfo.InvariantCulture),
            }),
            settings);

    /// <summary>
    /// <c>list_runs</c> as a table, by the same rule as <see cref="Rooms"/> — but naming the room,
    /// the author and the first line of what was written rather than a subject id (SPEC §11).
    /// The id column stays: <c>get_run</c> is asked with it.
    ///
    /// When it ended and how long it took, rather than two absolute instants. The pair
    /// <c>queued_at</c>/<c>started_at</c> exists in the table (SPEC §4), but a person asking for
    /// the list wants «когда закончилось» and «сколько шло» — and the second of those was the
    /// question the schema could not answer at all until docs/bugs/14.
    /// </summary>
    public static string Runs(IReadOnlyList<RunListEntry> runs, WatcherSettings settings) =>
        Table(
            ["id", "status", "category", "room", "author", "finished_at", "took", "gist"],
            runs.Select(run => new[]
            {
                run.Id.ToString(CultureInfo.InvariantCulture),
                Lower(run.Status),
                run.Mode is null ? run.Category : $"{run.Category}/{run.Mode}",
                run.Room ?? Absent,
                run.Author ?? Absent,
                Moment(run.FinishedAt),
                Took(run.Duration),
                run.Gist ?? Absent,
            }),
            settings);

    /// <summary>
    /// A duration as a person reads it, and never as a clock: seconds up to a minute, then
    /// minutes. Runs measured on the live workspace take 15 to 28 seconds, so <c>00:00:19</c>
    /// would spend six characters saying the two that matter.
    /// </summary>
    private static string Took(TimeSpan? duration) => duration switch
    {
        null => Absent,
        { TotalMinutes: < 1 } value =>
            $"{value.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)}s",
        { TotalHours: < 1 } value =>
            $"{value.TotalMinutes.ToString("0.#", CultureInfo.InvariantCulture)}m",
        var value => $"{value.Value.TotalHours.ToString("0.#", CultureInfo.InvariantCulture)}h",
    };

    /// <summary>
    /// One room as a transcript: a header with freshness and coverage, then a metadata line and
    /// a two-space-indented body per message. Cuts by <c>message_max_chars</c> and
    /// <c>output_max_chars</c> and states what it cut.
    /// </summary>
    public static RenderedOutput Transcript(RoomTranscript transcript, WatcherSettings settings)
    {
        var header = string.Join('\n', HeaderLines(transcript));
        var records = transcript.Messages
            .Select(message => RenderRecord(message, settings.MessageMaxChars))
            .ToList();

        // Every record is followed by an empty line, which is what separates it from the next.
        var fromHere = new int[records.Count + 1];
        for (var i = records.Count - 1; i >= 0; i--)
        {
            fromHere[i] = fromHere[i + 1] + records[i].Block.Length + 2;
        }

        // SPEC §11: the calling process has its own ceiling and would cut a long answer
        // silently, outside our code — so the client drops whole records from the old end until
        // the answer fits. The summary is part of what has to fit and it grows with the ids it
        // names, so it is measured again on every step.
        var shown = records.Count;
        while (shown > 0
            && header.Length + 2 + fromHere[records.Count - shown]
                + Summary(records, shown).Length > settings.OutputMaxChars)
        {
            shown--;
        }

        var text = new StringBuilder(header).Append("\n\n");
        foreach (var record in records.Skip(records.Count - shown))
        {
            text.Append(record.Block).Append("\n\n");
        }

        return new RenderedOutput
        {
            Text = text.Append(Summary(records, shown)).ToString(),
            ShownMessages = shown,
            TotalMessages = records.Count,

            // Only the records the answer actually holds: one dropped whole was not cut, it is
            // simply absent, and offering to ask for it "in full" would mislead.
            TruncatedMessageIds = CutIds(records, shown),
        };
    }

    /// <summary>
    /// The header of SPEC §11: name and kind with freshness on the first line, the bounds of
    /// guaranteed coverage on the second. Both lines are marked with <c>#</c>, and coverage
    /// belongs to the header rather than to a record, so an answer holding no messages at all
    /// still says whether that range was ever read (SPEC §6).
    /// </summary>
    private static IEnumerable<string> HeaderLines(RoomTranscript transcript)
    {
        var kind = transcript.Kind is { } value ? $" ({RoomKinds.ToRaw(value)})" : string.Empty;

        yield return $"# {transcript.RoomName ?? transcript.RoomId}{kind}"
            + $"  as_of {Moment(transcript.AsOf)}  source {Lower(transcript.Source)}";

        yield return $"# покрытие {Moment(transcript.CoverageFrom)} … {Moment(transcript.CoverageTo)}";
    }

    /// <summary>
    /// One record: the metadata line, then the body under a two-space indent. The indent goes on
    /// every line of the body <b>including an empty one</b> — records are separated by an empty
    /// line, so an unindented empty line inside a body would split the record in two (SPEC §11).
    /// </summary>
    private static (string Id, string Block, bool Cut) RenderRecord(CachedMessage message, int maxChars)
    {
        var metadata = new StringBuilder($"[{Moment(message.Ts)}] {message.Author}  id={message.Id}");

        // id= comes first, so the leading id= of the line is always the message's own.
        if (message.Tmid is { } tmid)
        {
            metadata.Append($"  tmid={tmid}");
        }

        if (message.UpdatedAt > message.Ts)
        {
            metadata.Append("  edited");
        }

        // SPEC §4, §6: the mark stays visible, because the text of a deleted message exists
        // nowhere else any more.
        if (message.Deleted)
        {
            metadata.Append("  deleted");
        }

        // SPEC §9, §11: the mark is on the row and the MCP answer has always carried it, so a
        // transcript without it made the two surfaces say different things about one message.
        // Worse, it is sometimes the only thing tying a message to the person — a mention of a
        // team he belongs to puts no name in the text at all (docs/bugs/21).
        if (message.MentionsMe != MentionsMeState.None)
        {
            metadata.Append("  mentions_me=").Append(MentionsMeStates.ToRaw(message.MentionsMe));
        }

        // Last on the line, after the one-word marks: this is the only field here that can run to
        // a couple of hundred characters, and a reader looking for "edited" should not have to
        // cross it (docs/bugs/20).
        if (message.Reactions is { } reactions)
        {
            metadata.Append("  reactions=").Append(reactions);
        }

        // docs/bugs/37: the identifier get_file is called with. On the metadata line and not in
        // the body, because it is a fact about the message rather than something somebody wrote.
        if (message.Files is { } files)
        {
            metadata.Append("  files=").Append(files);
        }

        var cut = message.Text is { } full && full.Length > maxChars;
        var body = cut ? message.Text![..maxChars] + BodyCutMark : message.Text;

        var block = new StringBuilder(metadata.ToString());
        if (body is not null)
        {
            foreach (var line in body.Split('\n'))
            {
                block.Append('\n').Append(BodyIndent).Append(line.TrimEnd('\r'));
            }
        }

        // What the message forwards, under the body and marked as somebody else's words
        // (docs/bugs/24). A forward has no body worth reading — Rocket.Chat writes it as a bare
        // link — so without this the record was an empty line with a URL in it.
        //
        // Still under the two-space indent of the body: a record is read back by that indent
        // alone (SPEC §11), and a line that broke it would split the record in two.
        if (message.Quote is { } quote)
        {
            foreach (var line in quote.Split('\n'))
            {
                block.Append('\n').Append(BodyIndent).Append(line.TrimEnd('\r'));
            }
        }

        return (message.Id, block.ToString(), cut);
    }

    /// <summary>
    /// The last line of SPEC §11: how many messages are shown out of how many, and which bodies
    /// were cut — with their ids, so each can be asked for separately and whole. It deliberately
    /// spells no <c>id=</c>: that token opens a metadata line, and a summary carrying it would
    /// read back as one more record.
    /// </summary>
    private static string Summary(IReadOnlyList<(string Id, string Block, bool Cut)> records, int shown)
    {
        var cut = CutIds(records, shown);
        var line = $"# показано {shown} из {records.Count}";

        return cut.Count == 0 ? line : $"{line}; обрезаны тела: {string.Join(", ", cut)}";
    }

    private static IReadOnlyList<string> CutIds(IReadOnlyList<(string Id, string Block, bool Cut)> records, int shown) =>
        records.Skip(records.Count - shown).Where(record => record.Cut).Select(record => record.Id).ToList();

    /// <summary>
    /// A table: the field names once, then one line per record, columns padded with spaces to
    /// the widest value. The padding of the last column is trimmed, so no line carries an
    /// invisible tail.
    /// </summary>
    private static string Table(string[] header, IEnumerable<string[]> rows, WatcherSettings settings)
    {
        var records = rows.Select(row => row.Select(Cell).ToArray()).ToList();

        var whole = Render(header, records);
        if (whole.Length <= settings.OutputMaxChars)
        {
            return whole;
        }

        // SPEC §11: whole records off the end, and the cut is announced. Rendered afresh on every
        // step rather than cut out of the finished text: a column is padded to its widest value,
        // so dropping the one room whose fname is a task title makes every remaining line
        // narrower — and a cut measured against the old widths would throw away rooms that fit.
        var shown = records.Count;
        string answer;

        do
        {
            shown--;
            answer = Render(header, records.Take(shown).ToList())
                + Newline
                + $"# показано {shown} из {records.Count}";
        }
        while (shown > 0 && answer.Length > settings.OutputMaxChars);

        return answer;
    }

    /// <summary>
    /// The header and these records, columns padded to the widest value among them. The padding
    /// of the last column is trimmed, so no line carries an invisible tail.
    /// </summary>
    private static string Render(string[] header, IReadOnlyList<string[]> records)
    {
        var lines = new List<string[]> { header };
        lines.AddRange(records);

        var widths = header
            .Select((_, column) => lines.Max(line => line[column].Length))
            .ToArray();

        return string.Join(
            Newline,
            lines.Select(line => string.Join(
                ColumnGap,
                line.Select((cell, column) => cell.PadRight(widths[column]))).TrimEnd()));
    }

    /// <summary>
    /// One cell, cut to <see cref="CellMaxChars"/> and marked where it was cut. The mark counts
    /// against the ceiling, so a cut cell is never wider than an uncut one.
    /// </summary>
    private static string Cell(string value) =>
        value.Length <= CellMaxChars
            ? value
            : value[..(CellMaxChars - CellCutMark.Length)] + CellCutMark;

    /// <summary>SPEC §4: one time format everywhere, and an absent instant says so outright.</summary>
    private static string Moment(DateTimeOffset? value) =>
        value is null ? Absent : RocketTime.ToIso(value.Value);

    /// <summary>
    /// <c>WaitingUser</c> → <c>waiting_user</c> — the spelling of the schema and of
    /// <c>settings.ini</c>, so a rendered value reads back as the value that was stored.
    /// </summary>
    private static string Lower<T>(T value)
        where T : struct, Enum
    {
        var text = new StringBuilder();

        foreach (var character in value.ToString()!)
        {
            if (char.IsUpper(character) && text.Length > 0)
            {
                text.Append('_');
            }

            text.Append(char.ToLowerInvariant(character));
        }

        return text.ToString();
    }
}
