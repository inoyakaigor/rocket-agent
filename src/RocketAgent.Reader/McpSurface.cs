using System.Globalization;
using RocketAgent.Core;

namespace RocketAgent.Reader;

/// <summary>
/// The MCP surface of SPEC §11 — one of the two shapes over the one core. It registers the
/// operations of §11 and nothing else: the operation that changes the collector's behaviour
/// lives on the other binary and only as a CLI, because an agent reading untrusted message text
/// must not be able to widen what gets downloaded.
///
/// The one operation here that writes is <c>retry_run</c>, and what it writes is a row of our
/// own <c>agent_runs</c>. That is a different thing from <c>set_room</c>: it asks for work that
/// the message already asked for once and it reaches Rocket.Chat with nothing at all, so the
/// read-only promise of §1 holds across it.
/// </summary>
public sealed class McpSurface
{
    private readonly ReadOperations _operations;
    private readonly WatcherSettings _settings;

    /// <summary>
    /// Needed by the one gated tool of SPEC §11.1 and by nothing else, so it is optional: a
    /// surface assembled without it simply has no <c>set_room</c> to offer, which is what the
    /// release registration wants.
    /// </summary>
    private readonly IRoomStore? _rooms;

    public McpSurface(
        ReadOperations operations,
        WatcherSettings settings,
        IRoomStore? rooms = null,
        bool debug = false)
    {
        _rooms = rooms;

        // SPEC §11.1: the gated tools are added here, at construction, out of a flag that came
        // off the command line. Not decided per call — a surface whose list of tools could
        // change during its life is one an agent could talk into changing it.
        Tools = debug && rooms is not null
            ? [.. ReadTools, .. DebugTools.All]
            : ReadTools;

        // The same ReadOperations both surfaces stand on, never a second copy of the read order
        // of SPEC §6 — a copy would be a second place for the freshness window to drift.
        _operations = operations;
        _settings = settings;
    }

    /// <summary>
    /// The registration point: the read operations of the SPEC §11 table that this surface can
    /// actually serve, each with its description and argument schema. §11 «объявленное обязано
    /// работать» — a tool in the list is a promise the agent will act on, and a refusal saying
    /// "not implemented yet" it cannot tell from a breakage. All nine operations of the table
    /// of §11 are here; the one operation that changes the collector deliberately is not.
    /// </summary>
    public IReadOnlyList<McpToolDescriptor> Tools { get; }

    /// <summary>The nine operations of the §11 table, the whole release surface.</summary>
    private static IReadOnlyList<McpToolDescriptor> ReadTools { get; } =
    [
        new McpToolDescriptor
        {
            Name = "list_rooms",
            Description = "Комнаты Rocket.Chat — рабочего мессенджера команды, где обсуждают "
                + "задачи и упоминают людей. Отсюда начинают любой вопрос про чат: «в каком "
                + "чате обсуждают X», «есть ли комната по задаче», «где меня упоминали». "
                + "Отдаёт name, kind, depth, attention, границы покрытия и число сообщений в "
                + "кэше — читать сообщения для навигации не нужно. Фильтры комбинируются по "
                + "«и»; без них отдаётся весь список.",
            Arguments =
            [
                // SPEC §11: all four are optional and narrow together. A required one would take
                // away the bare "покажи комнаты" call the triage skill and the human both make;
                // an undeclared one would leave the agent pulling all 195 rooms and reading the
                // truncation summary back as the answer.
                Argument("query", "Подстрока по name и fname; регистр не важен.", required: false),
                Argument("depth", "unset | none | recent | full — в написании схемы.", required: false),
                Argument("attention", "ignore | mentions | digest — в написании схемы.", required: false),
                Argument("limit", "Сколько строк максимум. Без него — только output_max_chars.", required: false),
            ],
        },
        new McpToolDescriptor
        {
            Name = "get_history",
            Description = "Чтение переписки в комнате Rocket.Chat: хвост или закрытый "
                + "диапазон. Сюда идут по «прочитай чат по задаче», «что писали в комнате X», "
                + "«что обсуждали вчера», «что я пропустил». Ответ несёт as_of, source и "
                + "границы гарантированного покрытия этой комнаты.",
            Arguments =
            [
                // docs/bugs/43: «как его отдаёт list_rooms» закрывало единственный путь к
                // комнате, которой в кэше ещё нет — list_rooms ищет только по кэшу, и после
                // пустого ответа агент считал комнату недоступной. Читающий путь поднимает
                // такую комнату с сервера сам (docs/bugs/13), и теперь это написано там, где
                // агент это читает.
                Argument(
                    "room",
                    "Идентификатор или имя комнаты. Комнату, которой нет в list_rooms, "
                    + "читатель поднимет с сервера сам — имя из ссылки на сообщение подходит.",
                    required: true),
                Argument(
                    "limit",
                    "Сколько последних сообщений вернуть. Для диапазона (from/to) не "
                    + "нужен: там границы задают выборку, а объём режет output_max_chars.",
                    required: false),

                // SPEC §11, «объявленное обязано работать»: the table also lists before?, but
                // the core narrows a read by from/to alone — an argument declared here and
                // ignored below would tell the agent it read the older part of the room.
                Argument("from", "Начало диапазона (ISO 8601, UTC).", required: false),
                Argument("to", "Конец диапазона (ISO 8601, UTC).", required: false),
            ],
        },
        new McpToolDescriptor
        {
            Name = "get_thread",
            Description = "Чтение треда Rocket.Chat: корень и ответы на него. Нужен, когда в "
                + "транскрипте у сообщения стоит tmid — обсуждение идёт там, а не в общем "
                + "потоке комнаты. Комната выводится из корня, больше ничего указывать не "
                + "нужно.",
            Arguments =
            [
                // SPEC §11: get_thread(tmid) takes exactly this one argument, and without it
                // there is nothing to derive the room from.
                Argument("tmid", "Идентификатор корневого сообщения треда.", required: true),
            ],
        },
        new McpToolDescriptor
        {
            Name = "search_messages",
            Description = "Поиск по сообщениям Rocket.Chat: по подстроке, по автору, по "
                + "пометке «меня упомянули» или по любому их сочетанию — по всем комнатам "
                + "сразу, если не сузить. Отвечает на «где обсуждали тикет», «кто меня "
                + "упоминал», «что писали про X», «мои последние сообщения». Свежесть приходит "
                + "по значению на каждую задетую комнату.",
            Arguments =
            [
                // Either one alone is a question, so neither is required — but the pair being
                // absent is not: that is the tail of a room, and get_history answers it better
                // (docs/bugs/20).
                Argument("query", "Искомая подстрока; регистр не важен. Можно опустить, если задан author.", required: false),
                Argument(
                    "author",
                    "Только сообщения этого человека — его username, как в строке транскрипта. "
                        + "Без query это «последние N его сообщений». Так и спрашивают про свои "
                        + "собственные сообщения: пометки для них нет.",
                    required: false),

                // The only way to ask «упоминали ли меня здесь»: a mention of a team the user
                // belongs to leaves no name in the text, so a search by username answers "нет"
                // about a message that does concern him (docs/bugs/21).
                Argument(
                    "mentions",
                    "Только сообщения с этой пометкой: personal — адресовано пользователю "
                        + "лично, его команде, его треду или это личный чат; everyone — @all "
                        + "или @here; any — и то и другое; none — не касается его. Так и "
                        + "спрашивают «меня тут упоминали»: по тексту это не ищется, имени в "
                        + "нём может не быть.",
                    required: false),

                // SPEC §11 marks room with a question mark: a search over every room is the
                // default, and demanding a room here would take that default away.
                Argument("room", "Ограничить поиск одной комнатой. По умолчанию — по всем.", required: false),
                Argument(
                    "limit",
                    "Сколько совпадений вернуть. Без него — сколько поместится в ответ.",
                    required: false),
            ],
        },
        new McpToolDescriptor
        {
            Name = "resolve_message",
            Description = "Сообщение Rocket.Chat по ссылке или идентификатору — когда человек "
                + "прислал ссылку вида …/channel/<комната>?msg=<id> и спрашивает, что там. "
                + "Работает и на недоступный чат: кэш, затем цитата, затем один запрос к "
                + "серверу. Поле From говорит, что из трёх сработало; при From=quote RoomId "
                + "в ответе — комната цитаты, а не та, куда ведёт ссылка: её читают через "
                + "get_history по имени из ссылки.",
            Arguments =
            [
                Argument("url_or_id", "Ссылка вида ?msg=… либо голый идентификатор.", required: true),
            ],
        },
        new McpToolDescriptor
        {
            Name = "get_file",
            Description = "Путь к локальному файлу вложения из сообщения Rocket.Chat — когда "
                + "в переписке прислали документ или картинку и надо их прочитать. Если файл "
                + "ещё не скачан, скачивает и отдаёт путь.",
            Arguments =
            [
                Argument("file_id", "Идентификатор вложения из сообщения.", required: true),
            ],
        },
        new McpToolDescriptor
        {
            Name = "list_runs",
            Description = "Результаты работы вотчера. Он же дайджест: "
                + "list_runs(category='digest', since=…) — это и есть сводка, отдельного "
                + "механизма сборки и рассылки нет.",
            Arguments =
            [
                // SPEC §11 spells the signature out as list_runs(since?, category?, status?):
                // three filters, all optional and narrowing together, and no fourth — an
                // argument the core ignores would tell the agent it narrowed a read it did not.
                Argument("since", "Оставить прогоны, начатые не раньше момента (ISO 8601, UTC).", required: false),
                Argument("category", "Имя категории либо unclassified.", required: false),
                Argument(
                    "status",
                    "pending | running | done | failed | waiting_user — в написании схемы.",
                    required: false),
            ],
        },
        new McpToolDescriptor
        {
            Name = "get_run",
            Description = "Полный отчёт одного прогона: категория, режим, статус и текст, "
                + "который оставил классификатор или исполнитель.",
            Arguments =
            [
                Argument("id", "Идентификатор прогона, как его отдаёт list_runs.", required: true),
            ],
        },
        new McpToolDescriptor
        {
            Name = "retry_run",
            Description = "Поставить упавший прогон обратно в очередь: заводится новый pending "
                + "по тому же сообщению, вотчер подхватит его на ближайшем такте. Старая строка "
                + "и её отчёт остаются как есть. Если по этому сообщению уже стоит pending или "
                + "running — не делает ничего и говорит об этом.",
            Arguments =
            [
                Argument("id", "Идентификатор упавшего прогона, как его отдаёт list_runs.", required: true),
            ],
        },
        new McpToolDescriptor
        {
            Name = "close_run",
            Description = "Пометить прогон разобранным: статус становится closed, и он перестаёт "
                + "висеть в waiting_user. Это говорит человек, а не вотчер — например, когда дело "
                + "уже сделано руками в самом чате. Отчёт сохраняется; note дописывается к нему "
                + "отдельной строкой. Повторный вызов ничего не меняет.",
            Arguments =
            [
                Argument("id", "Идентификатор прогона, как его отдаёт list_runs.", required: true),
                Argument("note", "Чем дело кончилось, одной строкой. Необязательно.", required: false),
            ],
        },
    ];

    /// <summary>
    /// Calls one registered tool. A refusal from the core becomes a tool error carrying its
    /// wording; truncation marks and freshness travel out with the answer.
    /// </summary>
    public async Task<McpToolResult> InvokeAsync(
        string tool,
        IReadOnlyDictionary<string, string?> arguments,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return tool switch
            {
                "list_rooms" => Rooms(_operations.ListRooms(
                    Optional(arguments, "query"),
                    Depth(arguments, "depth"),
                    Attention(arguments, "attention"),
                    Cap(arguments, "limit"))),
                "get_history" => Transcript(await HistoryAsync(arguments, cancellationToken)),
                "get_thread" => Transcript(
                    await _operations.GetThreadAsync(Required(arguments, "tmid"), cancellationToken)),
                "search_messages" => Search(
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
                "get_file" => Fetched(
                    await _operations.GetFileAsync(
                        Required(arguments, "file_id"),
                        cancellationToken)),
                "list_runs" => Listed(_operations.ListRuns(
                    Moment(arguments, "since"),
                    Optional(arguments, "category"),
                    Status(arguments, "status"))),

                // SPEC §11: an unknown id leaves the core as a refusal and arrives below as a
                // tool error naming it — never as an empty success, which the agent could not
                // tell from a run that finished with nothing to say.
                "get_run" => Reported(_operations.GetRun(Number(arguments, "id"))),

                // SPEC §11: on this surface too, and on the release one — the runs that need
                // retrying sit in the base of the person reading them, not behind a flag he
                // starts by hand. It writes to our own agent_runs and nowhere else, so the
                // read-only promise of §1 about Rocket.Chat is untouched.
                "retry_run" => Requeued(_operations.RetryRun(Number(arguments, "id"))),

                // SPEC §11.1: writes to our own agent_runs and nowhere else, like retry_run,
                // so the read-only promise of §1 about Rocket.Chat is untouched.
                "close_run" => Closed(
                    _operations.CloseRun(Number(arguments, "id"), Optional(arguments, "note"))),
                // SPEC §11.1: reachable only when the flag put it in the list above, so a call
                // without the flag falls through to the refusal below — and _rooms cannot be
                // null here, because the tool is not offered without it.
                DebugTools.SetRoom when Tools.Any(offered => offered.Name == DebugTools.SetRoom) =>
                    Marked(RoomMarkup.Apply(
                        _rooms!,
                        Required(arguments, "room"),
                        Depth(arguments, "depth"),
                        Attention(arguments, "attention"))),

                _ => Failed($"tool '{tool}' is not registered on this surface"),
            };
        }
        catch (InvalidOperationException refusal)
        {
            // SPEC §11: every refusal of the core — an unknown room, a thread root nobody
            // downloaded, a message that is neither ours nor quoted — arrives as a tool error in
            // the words the core refused with. An empty success would read as "nobody wrote
            // there", and the agent could not tell the two apart.
            return Failed(refusal.Message);
        }
        catch (RocketRequestFailed refused)
        {
            // SPEC §5, §11: the server refusing is an outcome, not a crash. A read catches the
            // room's tail up (§6), so this reaches every operation that touches a stale room —
            // and the status is the message: 401 means reissue the token, 429 means wait. A
            // stack trace escaping the process says neither.
            return Failed(refused.Message);
        }
    }

    private static McpToolArgument Argument(string name, string description, bool required) =>
        new() { Name = name, Description = description, Required = required };

    /// <summary>
    /// SPEC §11.1: a refusal from the markup is a tool error carrying its wording, and a change
    /// comes back as the line the watcher's own command prints. An empty success would leave an
    /// agent unable to tell "the room is now downloading" from "nothing happened".
    /// </summary>
    private static McpToolResult Marked(RoomMarkupResult applied) =>
        applied.Refusal is { } refusal
            ? Failed(refusal)
            : new McpToolResult { IsError = false, Line = applied.Line };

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
    /// A read of one room as structures. The ceiling of SPEC §11 is measured on the JSON this
    /// surface sends and not on the transcript the CLI prints: the two are the same records, but
    /// a record costs about three times as much as an object as it does as two indented lines,
    /// so the text fitting said nothing about the answer fitting. Measured live: a day of one
    /// room fitted the transcript ceiling and left as an answer of 67779 characters, three times
    /// output_max_chars, with the surface reporting all 58 messages shown out of 58.
    /// </summary>
    private McpToolResult Transcript(RoomTranscript transcript)
    {
        var messages = transcript.Messages.Select(Cut).ToList();

        // SPEC §11: an operation over one room carries one freshness entry.
        RoomFreshness[] rooms =
        [
            new RoomFreshness
            {
                RoomId = transcript.RoomId,
                AsOf = transcript.AsOf,
                Source = transcript.Source,
                CoverageFrom = transcript.CoverageFrom,
                CoverageTo = transcript.CoverageTo,
            },
        ];

        // Oldest first out of the core, so the old edge SPEC §11 drops from is the head.
        return Bounded(
            messages.Count,
            shown => Answer(messages.TakeLast(shown).ToList(), rooms, messages.Count));
    }

    private McpToolResult Search(SearchResult search)
    {
        var messages = search.Messages.Select(Cut).ToList();

        // Newest first out of the store — `ORDER BY ts DESC` (SPEC §4) — so here the old edge is
        // the tail. SPEC §11: a search walks many rooms, and one as_of for such an answer would
        // lie about the stalest of them, so the per-room entries of the core travel out as they
        // are even when the ceiling took the last message of a room with them: they say the
        // search reached that room, which stays true.
        return Bounded(
            messages.Count,
            shown => Answer(messages.Take(shown).ToList(), search.Rooms, messages.Count));
    }

    /// <summary>
    /// One answer over messages, with the marks SPEC §11 requires of it: how many records it
    /// holds out of how many the operation found, and which of those bodies were cut.
    /// </summary>
    private McpToolResult Answer(
        IReadOnlyList<CachedMessage> shown,
        IReadOnlyList<RoomFreshness> rooms,
        int total) => new()
        {
            IsError = false,
            Messages = shown,
            Rooms = rooms,
            ShownMessages = shown.Count,
            TotalMessages = total,
            TruncatedMessageIds = CutIds(shown),
        };

    /// <summary>
    /// The widest answer that fits <c>output_max_chars</c>. Whole records off the old edge and
    /// the count says how many are shown out of how many — the rule the transcript already
    /// follows (SPEC §11), and not a second one for this surface.
    /// </summary>
    private McpToolResult Bounded(int total, Func<int, McpToolResult> answer)
    {
        var whole = answer(total);

        if (McpJson.Length(whole) <= _settings.OutputMaxChars)
        {
            return whole;
        }

        // Halved rather than stepped down a record at a time: the length only grows with the
        // records kept, and here every trial costs a whole serialisation rather than a lookup in
        // an array of lengths. A range read with no limit spans as much as a month of a busy
        // room, and stepping would serialise the answer once per dropped record.
        var fits = 0;
        var over = total;

        while (over - fits > 1)
        {
            var shown = fits + ((over - fits) / 2);

            if (McpJson.Length(answer(shown)) <= _settings.OutputMaxChars)
            {
                fits = shown;
            }
            else
            {
                over = shown;
            }
        }

        return answer(fits);
    }

    private McpToolResult Resolved(ResolvedMessage resolved)
    {
        var message = new CachedMessage
        {
            Id = resolved.MessageId,
            RoomId = resolved.RoomId,
            Author = resolved.Author,
            Ts = resolved.Ts,

            // Nothing in a resolved message says it was ever edited, and an UpdatedAt ahead of
            // Ts would invent that mark.
            UpdatedAt = resolved.Ts,
            Text = resolved.Text,
            Quote = resolved.Quote,
            Raw = string.Empty,
        };

        // docs/bugs/44: this is the operation TruncatedMessageIds sends the caller to, so the
        // ceiling here is the one on the whole answer and not message_max_chars. Cut by the
        // latter, a message over 4000 characters could not be read in full by anything at all —
        // the client named its id and then refused to hand it over, which is what cost the live
        // session the end of an instruction it had been asked to follow.
        var ceiling = _settings.OutputMaxChars;

        // SPEC §11: the freshness of the room the text came from, which for an answer out of a
        // quote is deliberately not the room the link points at.
        //
        // docs/bugs/43: and the step that answered travels with it, because that is what says
        // whether the room on the record is the room the link points at or the room the quote
        // was published in. Without it the caller cannot tell the two apart and reads a quote
        // as a message it has already downloaded.
        return Answer([CutTo(message, ceiling)], [resolved.Freshness], total: 1) with
        {
            From = resolved.From,

            // By the same ceiling the body was cut by: Answer measures against
            // message_max_chars, and an id listed here that resolve_message then hands over
            // whole sends the caller back for a message it already has.
            TruncatedMessageIds = IsCut(message, ceiling) ? [message.Id] : [],
        };
    }

    /// <summary>
    /// <c>list_rooms</c> as structures: the lines go out as they came off the core, because
    /// rendering them into a table is the CLI's half of SPEC §11 and not this one's.
    /// </summary>
    private static McpToolResult Rooms(IReadOnlyList<RoomListEntry> rooms) =>
        new() { IsError = false, RoomList = rooms };

    /// <summary>
    /// <c>get_file</c> answers with a path and not with bytes: SPEC §8 puts the file on disk
    /// under <c>cache\files</c>, and the caller opens it from there.
    /// </summary>
    /// <summary>
    /// <c>list_runs</c> and <c>get_run</c> as structures, the way the lines of
    /// <c>list_rooms</c> travel: rendering a list into a table is the CLI's half of SPEC §11.
    /// </summary>
    private static McpToolResult Listed(IReadOnlyList<RunListEntry> runs) =>
        new() { IsError = false, RunList = runs };

    /// <summary>
    /// <c>get_run</c>: the same entry <c>list_runs</c> hands out, and the report beside it
    /// (docs/bugs/27). The entry alone is what this surface used to answer, and it is the fields
    /// without the text — for a failed run that means the fact that it failed without the reason
    /// it failed for, which is the only thing the question was asked for.
    ///
    /// The report is cut at <c>output_max_chars</c> and says so when it is. <see cref="Bounded"/>
    /// cannot help here: it fits an answer by dropping whole records, and here there is one
    /// record whose text is the oversized part. Cutting silently is what SPEC §10 refuses for a
    /// summary, and for the same reason — a shortened answer that does not say it was shortened
    /// is a lie about completeness.
    /// </summary>
    private McpToolResult Reported(AgentRun run) =>
        new()
        {
            IsError = false,
            RunList = [_operations.Describe(run)],
            Report = run.Report is { } report && report.Length > _settings.OutputMaxChars
                ? report[.._settings.OutputMaxChars] + OutputFormat.BodyCutMark
                : run.Report,
        };

    /// <summary>
    /// <c>retry_run</c> answers with both halves of SPEC §11: the line saying what happened —
    /// queued, or already standing in the queue — and the run itself as a structure, named the
    /// way <c>list_runs</c> names one. Neither alone is enough: the line without the run leaves
    /// a bare id, and the run without the line leaves the agent unable to tell the two outcomes
    /// apart, since both are a success.
    /// </summary>
    private static McpToolResult Requeued(RunRetryResult retried) =>
        new() { IsError = false, Line = retried.Line, RunList = [retried.Run] };

    /// <summary>
    /// <c>close_run</c>, the same two halves <c>retry_run</c> answers with: the line saying what
    /// happened — closed now, or closed already — and the run itself, because both outcomes are
    /// a success and only the line tells them apart (docs/bugs/34).
    /// </summary>
    private static McpToolResult Closed(RunCloseResult closed) =>
        new() { IsError = false, Line = closed.Line, RunList = [closed.Run] };

    private static McpToolResult Fetched(string path) =>
        new() { IsError = false, FilePath = path };

    private static McpToolResult Failed(string message) =>
        new() { IsError = true, ErrorMessage = message };

    /// <summary>
    /// A body over the ceiling is cut here too, and marked in the place it broke — otherwise the
    /// id in <see cref="McpToolResult.TruncatedMessageIds"/> would name a message the answer
    /// handed over whole (SPEC §11).
    ///
    /// The ceiling is an argument because the two cases are different (docs/bugs/44):
    /// <c>message_max_chars</c> keeps one long message from crowding a transcript out of many,
    /// and an answer of one record has nothing to crowd out. There it is
    /// <c>output_max_chars</c> — the bound of §11 on the whole answer, and the one that makes
    /// "ask for it separately and in full" true.
    /// </summary>
    private static CachedMessage CutTo(CachedMessage message, int ceiling) =>
        IsCut(message, ceiling)
            ? message with { Text = message.Text![..ceiling] + OutputFormat.BodyCutMark }
            : message;

    private CachedMessage Cut(CachedMessage message) => CutTo(message, _settings.MessageMaxChars);

    private IReadOnlyList<string> CutIds(IReadOnlyList<CachedMessage> messages) =>
        messages.Where(message => IsCut(message, _settings.MessageMaxChars))
            .Select(message => message.Id)
            .ToList();

    private static bool IsCut(CachedMessage message, int ceiling) =>
        message.Text is { } text && text.Length > ceiling;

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
    /// The <c>depth</c> filter of <c>list_rooms</c>, in the spelling the schema stores and the
    /// table renders — <c>recent</c> and not <c>Recent</c> (SPEC §4), so the value an agent reads
    /// out of one answer is the value it can filter the next one by. A word outside the four is
    /// a refusal and never a dropped filter: the whole list would come back as "these are the
    /// rooms that matched" (SPEC §11).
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
    /// The <c>status</c> filter arrives in the spelling the schema stores and the table renders
    /// — <c>waiting_user</c> and not <c>WaitingUser</c> (SPEC §4). A word outside the five is a
    /// refusal rather than a filter matching nothing: an empty list reads as "the watcher did
    /// nothing" (SPEC §11).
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
