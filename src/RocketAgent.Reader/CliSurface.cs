using System.Globalization;
using System.Text;
using RocketAgent.Core;

namespace RocketAgent.Reader;

/// <summary>
/// The CLI surface of SPEC §11 — the second shape over the one core, for Claude Code and for
/// debugging by hand. The commands are the MCP tools: the same names and the same arguments,
/// because two surfaces of one interface that drift apart become two interfaces. The rendering
/// is the one <see cref="OutputFormat"/> and never a layout of its own.
/// </summary>
public sealed class CliSurface
{
    /// <summary>SPEC §11: zero on success, non-zero on a refusal.</summary>
    private const int Success = 0;

    private const int Refused = 1;

    private readonly ReadOperations _operations;
    private readonly WatcherSettings _settings;
    private readonly McpSurface _tools;

    public CliSurface(ReadOperations operations, WatcherSettings settings)
    {
        // The same ReadOperations the MCP surface stands on, never a second copy of the read
        // order of SPEC §6.
        _operations = operations;
        _settings = settings;

        // And the command list is read off that surface instead of being written again here:
        // SPEC §11 gives the two shapes one set of names and arguments, so there is one list.
        _tools = new McpSurface(operations, settings);
    }

    /// <summary>
    /// The encoding of the output, stated outright (SPEC §11): the calling process takes the
    /// answer as bytes, so Cyrillic and emoji reach the agent whatever the console font is. No
    /// byte order mark — the caller reads the stream as data, and a preamble would be data too.
    /// </summary>
    public static Encoding OutputEncoding { get; } =
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// The commands, one per MCP tool of <see cref="McpSurface.Tools"/> and with the very same
    /// arguments. Not a second list: a command the MCP surface does not have, or an argument
    /// spelled differently here, would make the two surfaces two interfaces.
    /// </summary>
    public IReadOnlyList<McpToolDescriptor> Commands => _tools.Tools;

    /// <summary>
    /// Runs one command line, e.g. <c>get_history --room room-a --limit 50</c>. An unknown
    /// command and a missing required argument come back as a non-zero code with a readable
    /// message and never as an exception thrown at the caller.
    /// </summary>
    public async Task<CliResult> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        // SPEC §1: a bare rocket-reader is a CLI run and not the transport, so it explains
        // itself here instead of hanging on stdin as an MCP server.
        if (args.Count == 0)
        {
            return Refusal($"no command given; expected one of: {Names()}");
        }

        if (Commands.SingleOrDefault(command => command.Name == args[0]) is not { } chosen)
        {
            return Refusal($"unknown command '{args[0]}'; expected one of: {Names()}");
        }

        try
        {
            var arguments = Parse(chosen, args.Skip(1).ToList());

            return new CliResult
            {
                ExitCode = Success,
                Stdout = await RenderAsync(chosen.Name, arguments, cancellationToken),
            };
        }
        catch (InvalidOperationException refusal)
        {
            // Both an unusable command line and a refusal of the core end here: SPEC §11 wants a
            // code and a line on stderr, and a stack trace escaping the process is neither.
            return Refusal(refusal.Message);
        }
        catch (RocketRequestFailed refused)
        {
            // SPEC §5, §11: the server refusing is an outcome, not a crash. A read catches the
            // room's tail up (§6), so this reaches every operation that touches a stale room —
            // and the status is the message: 401 means reissue the token, 429 means wait. A
            // stack trace escaping the process says neither.
            return Refusal(refused.Message);
        }
    }

    private static CliResult Refusal(string message) =>
        new() { ExitCode = Refused, Stderr = message };

    private string Names() => string.Join(", ", Commands.Select(command => command.Name));

    /// <summary>
    /// <c>--name value</c> pairs against the schema of the chosen command. Every refusal here is
    /// a sentence naming what is wrong — including <b>which</b> argument is missing, so the
    /// caller does not have to read our source to fix the line.
    /// </summary>
    private static IReadOnlyDictionary<string, string?> Parse(
        McpToolDescriptor command,
        IReadOnlyList<string> words)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);

        for (var at = 0; at < words.Count; at++)
        {
            if (!words[at].StartsWith("--", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"unexpected word '{words[at]}': arguments are given as --name value");
            }

            var name = words[at][2..];
            if (command.Arguments.All(argument => argument.Name != name))
            {
                throw new InvalidOperationException($"command '{command.Name}' has no argument '{name}'");
            }

            if (at + 1 == words.Count)
            {
                throw new InvalidOperationException($"argument '{name}' was given without a value");
            }

            values[name] = words[++at];
        }

        var missing = command.Arguments
            .Where(argument => argument.Required && !values.ContainsKey(argument.Name))
            .Select(argument => argument.Name)
            .ToList();

        return missing.Count == 0
            ? values
            : throw new InvalidOperationException(
                $"command '{command.Name}' is missing required arguments: {string.Join(", ", missing)}");
    }

    /// <summary>
    /// The answer as text. Every branch renders through <see cref="OutputFormat"/>: SPEC §11
    /// gives lists a table and messages a transcript, and a layout invented here would make the
    /// two surfaces disagree about what a line holds.
    /// </summary>
    private async Task<string> RenderAsync(
        string command,
        IReadOnlyDictionary<string, string?> arguments,
        CancellationToken cancellationToken) => command switch
        {
            "list_rooms" => OutputFormat.Rooms(
                _operations.ListRooms(
                    Optional(arguments, "query"),
                    Depth(arguments, "depth"),
                    Attention(arguments, "attention"),
                    Cap(arguments, "limit")),
                _settings),
            "get_history" => OutputFormat
                .Transcript(await HistoryAsync(arguments, cancellationToken), _settings)
                .Text,
            "get_thread" => OutputFormat
                .Transcript(
                    await _operations.GetThreadAsync(Required(arguments, "tmid"), cancellationToken),
                    _settings)
                .Text,
            "search_messages" => Found(
                await _operations.SearchMessagesAsync(
                    Optional(arguments, "query"),
                    Optional(arguments, "room"),
                    Cap(arguments, "limit") ?? int.MaxValue,
                    Optional(arguments, "author"),
                    Mentions(arguments, "mentions"),
                    cancellationToken)),
            "resolve_message" => Resolved(
                await _operations.ResolveMessageAsync(
                    Required(arguments, "url_or_id"),
                    cancellationToken)),
            // SPEC §8, §11: the answer is the path on disk, not the bytes — the caller opens it
            // from cache\files itself.
            "get_file" => await _operations.GetFileAsync(
                Required(arguments, "file_id"),
                cancellationToken),
            "list_runs" => OutputFormat.Runs(_operations.ListRuns(
                Moment(arguments, "since"),
                Optional(arguments, "category"),
                Status(arguments, "status")), _settings),
            "get_run" => Reported(_operations.GetRun(Number(arguments, "id"))),
            "retry_run" => Requeued(_operations.RetryRun(Number(arguments, "id"))),
            "close_run" => Closed(
                _operations.CloseRun(Number(arguments, "id"), Optional(arguments, "note"))),
            _ => throw new InvalidOperationException($"command '{command}' is not served by this surface"),
        };

    /// <summary>
    /// SPEC §11 gives <c>get_history</c> two readings in one operation: a closed range when both
    /// bounds are named, the tail otherwise.
    /// </summary>
    private Task<RoomTranscript> HistoryAsync(
        IReadOnlyDictionary<string, string?> arguments,
        CancellationToken cancellationToken)
    {
        var room = Required(arguments, "room");
        // SPEC §11: optional. For a range the bounds are the selection and a required ceiling
        // is a second one nobody asked for — an agent that omitted it got a validation error
        // instead of an answer, which is what happened in the first live session. Absent means
        // "as much as fits", and output_max_chars says how much that was.
        var limit = Cap(arguments, "limit") ?? int.MaxValue;

        return Optional(arguments, "from") is { } from && Optional(arguments, "to") is { } to
            ? _operations.GetRangeAsync(
                room,
                RocketTime.ParseIso(from),
                RocketTime.ParseIso(to),
                limit,
                cancellationToken)
            : _operations.GetHistoryAsync(room, limit, cancellationToken);
    }

    /// <summary>
    /// A search is a transcript per room it touched, and not one transcript over all of them:
    /// SPEC §11 gives freshness per room, and a single header would have to pick one room's
    /// <c>as_of</c> and lie about the rest.
    ///
    /// The budget, however, belongs to the whole answer and not to each group — SPEC §11 caps
    /// "one answer of the client". So it is spent down room by room, and rooms that no longer
    /// fit are announced rather than dropped in silence.
    /// </summary>
    private string Found(SearchResult search)
    {
        var groups = new List<string>();
        var spent = 0;
        var omitted = 0;

        foreach (var room in search.Rooms)
        {
            var remaining = _settings.OutputMaxChars - spent - (groups.Count > 0 ? Separator.Length : 0);
            var text = remaining <= 0
                ? string.Empty
                : OutputFormat.Transcript(
                    new RoomTranscript
                    {
                        RoomId = room.RoomId,
                        RoomName = room.RoomName,
                        Kind = room.Kind,
                        Messages = search.Messages
                            .Where(message => message.RoomId == room.RoomId)
                            .ToList(),
                        AsOf = room.AsOf,
                        Source = room.Source,
                        CoverageFrom = room.CoverageFrom,
                        CoverageTo = room.CoverageTo,
                    },
                    _settings with { OutputMaxChars = remaining }).Text;

            if (text.Length == 0 || text.Length > remaining)
            {
                omitted++;
                continue;
            }

            spent += text.Length + (groups.Count > 0 ? Separator.Length : 0);
            groups.Add(text);
        }

        if (omitted > 0)
        {
            groups.Add($"комнат не показано: {omitted} — ответ упёрся в output_max_chars");
        }

        return string.Join(Separator, groups);
    }

    /// <summary>
    /// One run whole (SPEC §11): the table line of <see cref="OutputFormat.Runs"/> first, so the
    /// fields read exactly as they do in <c>list_runs</c>, and then the report under the
    /// two-space indent SPEC §11 gives a body. A report is multi-line and unbounded — it is the
    /// classifier's own words (SPEC §10) — so it cannot go into a cell of the table without
    /// breaking the newlines or cutting the text.
    /// </summary>
    private string Reported(AgentRun run)
    {
        var table = OutputFormat.Runs([_operations.Describe(run)], _settings);
        if (run.Report is not { } report)
        {
            return table;
        }

        var body = string.Join(
            '\n',
            report.Split('\n').Select(line => OutputFormat.BodyIndent + line.TrimEnd('\r')));

        return $"{table}{Separator}{body}";
    }

    /// <summary>
    /// What <c>retry_run</c> did, then the run it did it to — through the very
    /// <see cref="OutputFormat.Runs"/> <c>list_runs</c> prints, so the run is named by its room,
    /// its author and the first line of the message and not by a bare id (SPEC §11). The line
    /// comes first because it is the answer to the question that was asked; the table below it
    /// says which run the answer is about.
    /// </summary>
    private string Requeued(RunRetryResult retried) =>
        $"{retried.Line}{Separator}{OutputFormat.Runs([retried.Run], _settings)}";

    /// <summary>
    /// <c>close_run</c>, shaped like <see cref="Requeued"/>: the line first, because it is the
    /// answer to what was asked, and the table under it saying which run the answer is about
    /// (SPEC §11; docs/bugs/34).
    /// </summary>
    private string Closed(RunCloseResult closed) =>
        $"{closed.Line}{Separator}{OutputFormat.Runs([closed.Run], _settings)}";

    /// <summary>A blank line between the per-room transcripts of one search answer.</summary>
    private static readonly string Separator = new('\n', 2);

    /// <summary>
    /// One resolved message, under a line naming the step of SPEC §7 that answered
    /// (docs/bugs/43). The line comes first and is marked like the rest of the header, because
    /// it is what says whether the room below is the room the link points at: on an answer out
    /// of a quote it is the room where the quote was published, and nothing else on the screen
    /// tells the two apart.
    /// </summary>
    private string Resolved(ResolvedMessage resolved) =>
        $"# ответ из {Source(resolved.From)}\n"
        + OutputFormat.Transcript(
                Transcript(resolved),

                // docs/bugs/44: the body is cut by output_max_chars rather than by
                // message_max_chars. The latter keeps one long message from crowding a
                // transcript of many out, and there is nothing here to crowd out — while
                // cutting by it left a message over 4000 characters unreadable in full by any
                // operation at all, although TruncatedMessageIds sends the caller here for
                // exactly that.
                //
                // And the record itself is never dropped: the answer is that one message, so
                // the whole-answer ceiling is lifted and the header overshoots it by its own
                // two lines. Dropping the record the operation exists to fetch would leave
                // nothing to answer with.
                _settings with
                {
                    MessageMaxChars = _settings.OutputMaxChars,
                    OutputMaxChars = int.MaxValue,
                })
            .Text;

    /// <summary>The step of SPEC §7 in the words of the field it is read off.</summary>
    private static string Source(ResolvedFrom from) => from switch
    {
        ResolvedFrom.Cache => "кэша",
        ResolvedFrom.Quote => "цитаты — комната ниже та, где опубликована цитата",
        _ => "одного запроса к серверу",
    };

    /// <summary>
    /// One resolved message as a room of one, carrying the freshness of the room the text came
    /// from — which for an answer out of a quote is deliberately not the room the link points
    /// at (SPEC §7, §11).
    /// </summary>
    private static RoomTranscript Transcript(ResolvedMessage resolved) => new()
    {
        RoomId = resolved.RoomId,
        RoomName = resolved.Freshness.RoomName,
        Kind = resolved.Freshness.Kind,
        Messages =
        [
            new CachedMessage
            {
                Id = resolved.MessageId,
                RoomId = resolved.RoomId,
                Author = resolved.Author,
                Ts = resolved.Ts,

                // Nothing in a resolved message says it was ever edited, and an UpdatedAt ahead
                // of Ts would invent that mark.
                UpdatedAt = resolved.Ts,
                Text = resolved.Text,
                Quote = resolved.Quote,
                Raw = string.Empty,
            },
        ],
        AsOf = resolved.Freshness.AsOf,
        Source = resolved.Freshness.Source,
        CoverageFrom = resolved.Freshness.CoverageFrom,
        CoverageTo = resolved.Freshness.CoverageTo,
    };

    private static string Required(IReadOnlyDictionary<string, string?> arguments, string name) =>
        Optional(arguments, name)
        ?? throw new InvalidOperationException($"argument '{name}' is required and was not given");

    private static string? Optional(IReadOnlyDictionary<string, string?> arguments, string name) =>
        arguments.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>
    /// A required <c>limit</c> (SPEC §11). Below one is a refusal and not an empty answer: an
    /// agent cannot tell "nothing matched" from "you asked for none", and what it concludes from
    /// the empty answer is about the workspace rather than about its own argument.
    /// </summary>
    private static int Count(IReadOnlyDictionary<string, string?> arguments, string name)
    {
        var value = Required(arguments, name);

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
        {
            throw new InvalidOperationException($"argument '{name}' is not a number: '{value}'");
        }

        return Positive(count, name, value);
    }

    private static long Number(IReadOnlyDictionary<string, string?> arguments, string name)
    {
        var value = Required(arguments, name);

        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new InvalidOperationException($"argument '{name}' is not a number: '{value}'");
    }

    /// <summary>
    /// The <c>limit</c> of <c>list_rooms</c> (SPEC §11), which unlike the <c>limit</c> of a read
    /// is optional: without it the only ceiling is <c>output_max_chars</c>.
    /// </summary>
    private static int? Cap(IReadOnlyDictionary<string, string?> arguments, string name)
    {
        if (Optional(arguments, name) is not { } value)
        {
            return null;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
        {
            throw new InvalidOperationException($"argument '{name}' is not a number: '{value}'");
        }

        return Positive(count, name, value);
    }

    /// <summary>
    /// The one place a ceiling is checked for being a request at all. Zero is the value that
    /// matters: it comes back as an empty answer with a success code, which reads exactly like
    /// an answer — the same reason an unparseable filter is a refusal and never a dropped
    /// filter (SPEC §11).
    /// </summary>
    private static int Positive(int count, string name, string value) =>
        count > 0
            ? count
            : throw new InvalidOperationException($"argument '{name}' asks for no rows: '{value}'");

    /// <summary>
    /// The <c>depth</c> filter of <c>list_rooms</c>, in the spelling <c>set-room</c> writes and
    /// the table renders — <c>recent</c> and not <c>Recent</c> (SPEC §4), and parsed by the one
    /// <see cref="RoomDepths"/> both of them go through. A word outside the four is a refusal
    /// naming it and never a dropped filter: «которые ещё не разобраны» answered with the whole
    /// workspace looks exactly like an answer (SPEC §11).
    /// </summary>
    private static RoomDepth? Depth(IReadOnlyDictionary<string, string?> arguments, string name)
    {
        if (Optional(arguments, name) is not { } value)
        {
            return null;
        }

        return RoomDepths.TryParse(value, out var depth)
            ? depth
            : throw new InvalidOperationException($"argument '{name}' is not a room depth: '{value}'");
    }

    /// <summary>The <c>mentions</c> filter, by the same rule and in the same spelling (SPEC §9, §11).</summary>
    private static IReadOnlyList<MentionsMeState>? Mentions(
        IReadOnlyDictionary<string, string?> arguments,
        string name)
    {
        if (Optional(arguments, name) is not { } value)
        {
            return null;
        }

        return MentionsMeStates.TryParseFilter(value, out var states)
            ? states
            : throw new InvalidOperationException($"argument '{name}' is not a mentions_me filter: '{value}'");
    }

    /// <summary>The <c>attention</c> filter, by the same rule and in the same spelling (SPEC §4, §11).</summary>
    private static RoomAttention? Attention(IReadOnlyDictionary<string, string?> arguments, string name)
    {
        if (Optional(arguments, name) is not { } value)
        {
            return null;
        }

        return RoomAttentions.TryParse(value, out var attention)
            ? attention
            : throw new InvalidOperationException($"argument '{name}' is not a room attention: '{value}'");
    }

    private static DateTimeOffset? Moment(IReadOnlyDictionary<string, string?> arguments, string name) =>
        Optional(arguments, name) is { } value ? RocketTime.ParseIso(value) : null;

    /// <summary>
    /// The same spelling the schema stores and the table renders — <c>waiting_user</c> and not
    /// <c>WaitingUser</c> (SPEC §4), so the value a caller reads out of one answer is the value
    /// it can filter the next one by.
    /// </summary>
    private static RunStatus? Status(IReadOnlyDictionary<string, string?> arguments, string name)
    {
        if (Optional(arguments, name) is not { } value)
        {
            return null;
        }

        return RunStatuses.TryParse(value, out var status)
            ? status
            : throw new InvalidOperationException($"argument '{name}' is not a run status: '{value}'");
    }
}
