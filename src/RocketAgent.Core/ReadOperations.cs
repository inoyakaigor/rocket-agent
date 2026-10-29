using System.Globalization;
using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// The one core behind both surfaces of SPEC §11 — the operations themselves, with no MCP and no
/// CLI in sight. Cache first, then a freshness check (SPEC §6); every answer carries the
/// freshness of the rooms it was built from, per room and never per answer.
///
/// All of them read Rocket.Chat and only read it (SPEC §1). <c>retry_run</c> is the one that
/// writes, and it writes a row of our own <c>agent_runs</c> — the same table the cache is
/// already written into. Nothing leaves for the server, and nothing is marked read there.
/// </summary>
public sealed class ReadOperations
{
    private readonly IRoomStore _rooms;
    private readonly IMessageStore _messages;
    private readonly RoomReader _reader;
    private readonly IRocketServer _server;

    /// <summary>
    /// The attachment half of SPEC §8, behind <c>get_file</c>. <c>null</c> on a core assembled
    /// without it — the operation then refuses instead of answering with a path to nothing.
    /// </summary>
    private readonly FileSync? _files;

    /// <summary>
    /// The <c>agent_runs</c> half of SPEC §11, behind <c>list_runs</c>, <c>get_run</c> and
    /// <c>retry_run</c>.
    /// <c>null</c> on a core assembled without it — the operations then refuse instead of
    /// answering with an empty list, which an agent would read as "the watcher did nothing".
    /// </summary>
    private readonly IRunStore? _runs;

    /// <summary>
    /// Needed by <c>retry_run</c> alone, which stamps <c>started_at</c> on the row it queues
    /// (SPEC §4, §10). Every other operation of §11 only reads, so a core assembled without a
    /// clock still serves them and refuses that one.
    /// </summary>
    private readonly IClock? _clock;

    public ReadOperations(
        IRoomStore rooms,
        IMessageStore messages,
        RoomReader reader,
        IRocketServer server)
        : this(rooms, messages, reader, server, files: null)
    {
    }

    /// <summary>
    /// The same core with the file operation of SPEC §11 on it. Additive on purpose: a reader
    /// that never asks for an attachment needs neither the <c>files</c> table nor a data root.
    /// </summary>
    public ReadOperations(
        IRoomStore rooms,
        IMessageStore messages,
        RoomReader reader,
        IRocketServer server,
        FileSync? files)
        : this(rooms, messages, reader, server, files, runs: null)
    {
    }

    /// <summary>
    /// The same core with the runs half of SPEC §11 on it — <c>list_runs</c>, <c>get_run</c>
    /// and <c>retry_run</c>. Additive like the file half above; the clock is the last of them
    /// because only <c>retry_run</c> writes a row and so only it needs "now".
    /// </summary>
    public ReadOperations(
        IRoomStore rooms,
        IMessageStore messages,
        RoomReader reader,
        IRocketServer server,
        FileSync? files,
        IRunStore? runs,
        IClock? clock = null)
    {
        _rooms = rooms;
        _messages = messages;
        _reader = reader;
        _server = server;
        _files = files;
        _runs = runs;
        _clock = clock;
    }

    /// <summary>
    /// <c>list_runs(since?, category?, status?)</c> — the results of the watcher's work, and the
    /// digest itself: SPEC §11 makes <c>list_runs(category='digest', since=…)</c> the whole
    /// delivery mechanism, so there is no second one to build. Every filter is optional and they
    /// narrow together; the lines come back oldest first, as <c>idx_runs_queued</c> orders them.
    /// </summary>
    public IReadOnlyList<RunListEntry> ListRuns(
        DateTimeOffset? since = null,
        string? category = null,
        RunStatus? status = null) =>
        Runs().All()
            // Against queued_at and not started_at: `since` narrows the list to what came up
            // after a moment, and a run that is still pending came up without ever starting
            // (SPEC §4, §11).
            .Where(run => since is null || run.QueuedAt >= since)
            .Where(run => category is null || string.Equals(run.Category, category, StringComparison.Ordinal))
            .Where(run => status is null || run.Status == status)
            .Select(Readable)
            .ToList();

    /// <summary>
    /// The readable line of one run (SPEC §11) — what <c>get_run</c> puts above the report, so
    /// that a single run says the same things a list line does.
    /// </summary>
    public RunListEntry Describe(AgentRun run) => Readable(run);

    /// <summary>
    /// A run with the room, the author and the first line of the message joined in (SPEC §11).
    ///
    /// The subject is a message for a personal run and a room for a summary one (SPEC §4), so
    /// both are looked for and neither is required: a run over a subject the cache never
    /// downloaded still lists, with the fields it cannot fill left empty. Hiding it would be a
    /// run nobody can find.
    /// </summary>
    private RunListEntry Readable(AgentRun run)
    {
        var message = _messages.Find(run.SubjectId);
        var room = _rooms.Find(message?.RoomId ?? run.SubjectId);

        return new RunListEntry
        {
            Id = run.Id,
            Subject = run.SubjectId,
            Category = run.Category,
            Mode = run.Mode,
            Status = run.Status,
            FinishedAt = run.FinishedAt,
            Duration = run.Duration,
            Room = room?.Fname ?? room?.Name,
            Author = message?.Author,
            Gist = FirstLine(message?.Text),

            // docs/bugs/35: composed from the cache, so a person reading the list can open
            // the message instead of going to look for it by room and first line. docs/bugs/40:
            // with the thread, when the message is a reply in one — the room's main timeline
            // does not hold it, so the address without the thread opens on nothing.
            Link = MessageLink.For(_server.BaseUrl, room, message?.Id, message?.Tmid),
        };
    }

    /// <summary>
    /// The first non-empty line of the message. A whole body in a table cell would put back the
    /// wall of text §11 gives messages a transcript for.
    /// </summary>
    private static string? FirstLine(string? text) =>
        text?.ReplaceLineEndings("\n")
            .Split('\n')
            .FirstOrDefault(line => line.Trim().Length > 0)
            ?.Trim();

    /// <summary>
    /// <c>get_run(id)</c> — one run whole, <c>report</c> included, which is the only place the
    /// classifier's own words survive (SPEC §10, §11). An id with no row behind it is a refusal
    /// and never an empty answer.
    /// </summary>
    public AgentRun GetRun(long id) => Runs().Find(id) ?? throw new UnknownRunException(id);

    /// <summary>
    /// <c>close_run(id, note?)</c> — the human says this one needs nothing more (SPEC §11;
    /// docs/bugs/34).
    ///
    /// Without it <c>waiting_user</c> only grows. A run lands there when the watcher has gone as
    /// far as a background process can and a person has to take over; the person then takes over,
    /// and nothing anywhere records that they did. Measured 10 October: 33 runs waiting, 21 of
    /// them from September — two thirds of the pile was noise to read past every time.
    ///
    /// Its own status and not <c>done</c>: done means the executor finished the work, closed
    /// means a person looked and there is nothing left. Often those are not even the same event —
    /// the two runs that prompted this were already dealt with by hand in the chat itself, days
    /// before anybody opened the list.
    ///
    /// The note is appended to the report under a line of its own, and never replaces it: the
    /// classifier's words are what the row was for, and a person adding "уже сделал сам" is
    /// adding to the record rather than correcting it.
    ///
    /// A run still <c>pending</c> or <c>running</c> is refused. The watcher is about to write
    /// that row — closing it would be a decision taken about work nobody has seen yet, and the
    /// row would be overwritten anyway.
    /// </summary>
    public RunCloseResult CloseRun(long id, string? note = null)
    {
        var runs = Runs();
        var run = runs.Find(id) ?? throw new UnknownRunException(id);

        if (run.Status is RunStatus.Pending or RunStatus.Running)
        {
            throw new InvalidOperationException(
                $"прогон {id.ToString(CultureInfo.InvariantCulture)} ещё "
                + $"{RunStatuses.ToRaw(run.Status)} — вотчер вот-вот его перепишет. "
                + "Закрывать имеет смысл то, что уже закончилось");
        }

        if (run.Status is RunStatus.Closed)
        {
            return new RunCloseResult
            {
                Closed = false,
                Run = Readable(run),
                Line = $"прогон {id.ToString(CultureInfo.InvariantCulture)} уже закрыт — "
                    + "ничего не менялось",
            };
        }

        var was = RunStatuses.ToRaw(run.Status);

        var closed = run with
        {
            Status = RunStatus.Closed,
            Report = note is { Length: > 0 }
                ? $"{run.Report}\n\n# закрыто человеком: {note.Trim()}"
                : run.Report,
        };

        runs.Save(closed);

        return new RunCloseResult
        {
            Closed = true,
            Run = Readable(closed),
            Line = $"прогон {id.ToString(CultureInfo.InvariantCulture)} закрыт (был {was})",
        };
    }

    /// <summary>
    /// <c>retry_run(id)</c> — a fallen run back into the queue (SPEC §11).
    ///
    /// A run is raised once, by a message arriving (SPEC §9). There is no second arrival, so a
    /// run that failed stays failed for good and the work it stood for is quietly lost. What
    /// made the operation necessary was a batch of exactly that: runs whose executor had no
    /// rights of its own, all of which would pass now, and nothing to reach them with.
    ///
    /// The retry is a new <see cref="RunStatus.Pending"/> row over the same subject and nothing
    /// besides — the same insert <see cref="AgentPipeline.Enqueue"/> makes, picked up by the
    /// watcher on its next tick (SPEC §10). Enqueue itself cannot serve it: its own rule is one
    /// run per message, so it would hand back the very failed row being retried.
    ///
    /// The old row is left exactly as it stands, report included. Why the last attempt fell is
    /// the only thing that separates trying again from trying blindly.
    /// </summary>
    public RunRetryResult RetryRun(long id)
    {
        var runs = Runs();
        var run = runs.Find(id) ?? throw new UnknownRunException(id);

        // The queue classifies a message (SPEC §10), so a subject that is not one would be
        // queued only to die on the next tick with "message is not in the cache". Two cases land
        // here: a summary run, whose subject is a room (SPEC §4), and a run whose message the
        // cache no longer holds. A run raised to fail is worse than no run, so both are refused
        // rather than queued.
        if (_messages.Find(run.SubjectId) is null)
        {
            throw new InvalidOperationException(
                $"run '{id}' is over subject '{run.SubjectId}', which is not a message in the "
                + "cache: a summary run is raised by its room's schedule (SPEC §10) and a "
                + "message that is gone cannot be classified again");
        }

        // Idempotence, and the whole of the safeguard: repeating one retry has to cost nothing,
        // because a counter per run was deliberately put off. Both unfinished statuses block —
        // pending means nobody has looked at it yet, running means the classifier is talking to
        // the model right now, and a second row would buy the same answer twice.
        if (runs.All().FirstOrDefault(other =>
            string.Equals(other.SubjectId, run.SubjectId, StringComparison.Ordinal)
            && other.Status is RunStatus.Pending or RunStatus.Running) is { } waiting)
        {
            return new RunRetryResult
            {
                Queued = false,
                Run = Readable(waiting),
                Line = $"по этому сообщению уже стоит прогон {waiting.Id} "
                    + $"({RunStatuses.ToRaw(waiting.Status)}) — ничего не поставлено",
            };
        }

        var queued = runs.Add(new AgentRun
        {
            Id = 0,
            SubjectId = run.SubjectId,

            // Nothing of the old verdict travels: the classifier names the category again (SPEC
            // §10), and a row opening with the previous answer would claim a decision this
            // attempt has not made. The same opening a queued personal run has.
            Category = AgentCategory.Unclassified,
            Mode = null,
            Status = RunStatus.Pending,

            // Queued now, started by the watcher later — and this freshness is what keeps a
            // retried run out of the stale-queue threshold of §10.
            QueuedAt = Clock().UtcNow,
        });

        return new RunRetryResult
        {
            Queued = true,
            Run = Readable(queued),
            Line = $"прогон {run.Id} поставлен в очередь заново — новый прогон {queued.Id}; "
                + "вотчер подхватит его на ближайшем такте",
        };
    }

    /// <summary>
    /// The clock <c>retry_run</c> stamps <c>started_at</c> with, or a refusal saying it is not
    /// there — never <c>UtcNow</c> read on the spot, which would put the one moment of SPEC §4
    /// outside the clock every other moment goes through.
    /// </summary>
    private IClock Clock() =>
        _clock ?? throw new InvalidOperationException(
            "this core was assembled without a clock, retry_run cannot stamp started_at");

    /// <summary>
    /// The <c>agent_runs</c> half, or a refusal saying it is not there. Never an empty list
    /// instead: an agent would read that as "the watcher did nothing" and act on the silence
    /// (SPEC §11).
    /// </summary>
    private IRunStore Runs() =>
        _runs ?? throw new InvalidOperationException(
            "this core was assembled without the agent_runs half of SPEC §4, "
            + "list_runs, get_run and retry_run cannot be served");

    /// <summary>
    /// <c>get_file(file_id)</c> — the path to the local file, downloading it when there is none
    /// (SPEC §8, §11). Delegated whole to <see cref="FileSync"/>, the one place the rules of
    /// SPEC §8 live: a second copy here would be a second answer to "is this file on disk".
    /// </summary>
    public Task<string> GetFileAsync(string fileId, CancellationToken cancellationToken = default) =>
        (_files ?? throw new InvalidOperationException(
            "this core was assembled without the file half of SPEC §8, get_file cannot be served"))
        .EnsureLocalAsync(fileId, cancellationToken);

    /// <summary>
    /// <c>list_rooms(query?, depth?, attention?, limit?)</c> — navigation and triage (SPEC §11):
    /// the display name, kind, depth, attention, the bounds of guaranteed coverage and the
    /// number of messages <b>in cache</b>, one line per room. It reads no messages and asks the
    /// server for nothing: triage runs before the download, and a read here would pull in the
    /// history of exactly the rooms the user has not decided to read yet.
    ///
    /// Every filter is optional and they narrow together, so a bare call answers as it did
    /// before they existed. Narrowing here rather than at the ceiling is the point: measured,
    /// 195 rooms render into some 40000 characters against an <c>output_max_chars</c> of 20000,
    /// and none of the three real questions — which room a person wrote in, which rooms are
    /// still <c>unset</c>, which rooms have anything in them — wants the whole list.
    /// </summary>
    public IReadOnlyList<RoomListEntry> ListRooms(
        string? query = null,
        RoomDepth? depth = null,
        RoomAttention? attention = null,
        int? limit = null)
    {
        // Folded once and not once per room: the fold is the same for all of them, and the
        // rooms table is walked whole.
        var wanted = query is null ? null : CacheFunctions.Fold(query);

        return _rooms.All()

            // The filters run over the rooms table alone, before the projection below: every
            // entry costs a MAX(ts) and a COUNT per room, and paying that for rooms the caller
            // ruled out would make the narrowing cost more than the full list did.
            .Where(room => wanted is null || Matches(room, wanted))
            .Where(room => depth is null || room.Depth == depth)
            .Where(room => attention is null || room.Attention == attention)

            // Last of the four, so limit caps what the others left and not what the cache holds.
            .Take(limit ?? int.MaxValue)
            .Select(room => new RoomListEntry
            {
                RoomId = room.Id,

                // SPEC §4, §12.18: both names, because triage reads one and an agent looking
                // for a person matches the other. Either may be missing, and the id stands in
                // only when it is.
                Name = room.Name ?? room.Id,
                Fname = room.Fname ?? room.Name ?? room.Id,
                Kind = room.Kind,
                Depth = room.Depth,
                Attention = room.Attention,

                // SPEC §4, §6: the lower bound is synced_from and never MIN(ts) — the oldest
                // cached message says nothing about what was never downloaded.
                CoverageFrom = room.SyncedFrom,

                // And the upper bound is MAX(ts), which is why the table has no synced_to.
                CoverageTo = _messages.MaxTs(room.Id),
                CachedMessages = _messages.CountForRoom(room.Id),
            })
            .ToList();
    }

    /// <summary>
    /// The <c>query</c> of SPEC §11 — a substring of either name, already folded. Both names,
    /// because they diverge on rename and on discussions (SPEC §4) and the caller has whichever
    /// one it read: a slug out of a link, a display name off a message signature.
    ///
    /// Folded by <see cref="CacheFunctions.Fold"/>, the very function <c>search_messages</c>
    /// uses, and in memory rather than in SQL — SQLite's own <c>lower()</c> is ASCII-only, and
    /// this workspace names its rooms in Russian, so a fold left to the database would match
    /// nothing a human typed. The rooms table is some 200 rows, so there is no index to lose.
    /// </summary>
    private static bool Matches(Room room, string folded) =>
        Holds(room.Name, folded) || Holds(room.Fname, folded);

    private static bool Holds(string? name, string folded) =>
        CacheFunctions.Fold(name) is { } value
        && value.Contains(folded, StringComparison.Ordinal);

    /// <summary>
    /// <c>get_history(room, limit)</c> — the tail of a room (SPEC §6, §11). Answers from cache
    /// inside the deduplication window, catches the tail up outside it, never touches the server
    /// for a room with <see cref="RoomAttention.Ignore"/>, and refuses a room the watcher has
    /// not seen.
    /// </summary>
    public Task<RoomTranscript> GetHistoryAsync(
        string roomId,
        int limit,
        CancellationToken cancellationToken = default) =>

        // Delegated whole: the cache-first order of SPEC §6 has exactly one implementation, and
        // a second one here would be a second place for the freshness window to drift.
        _reader.GetHistoryAsync(roomId, limit, cancellationToken);

    /// <summary>
    /// <c>get_history(room, limit, from, to)</c> — a range, answered out of the cache alone. The
    /// answer still carries the coverage bounds, otherwise "nobody wrote in that range" would be
    /// indistinguishable from "we never downloaded it" (SPEC §11).
    /// </summary>
    public async Task<RoomTranscript> GetRangeAsync(
        string roomId,
        DateTimeOffset from,
        DateTimeOffset to,
        int limit,
        CancellationToken cancellationToken = default)
    {
        // SPEC §5, §6: a room the cache has never heard of is asked about rather than refused
        // (docs/bugs/13). One implementation, in the read path, so both entry points agree.
        var room = await _reader.RequireAsync(roomId, cancellationToken);
        roomId = room.Id;

        // SPEC §6: only the tail is ever fetched, so a range that ends inside what the cache
        // already holds is answered without a request — that half of the rule is right and
        // keeps a question about last week free.
        //
        // But "today" is a closed range too, and its upper bound is now. Answering that one out
        // of a stale cache returned an empty transcript while the messages sat on the server,
        // which is what the first live session ran into. So a range reaching past the newest
        // cached message catches the tail up first, through the same implementation the tail
        // read uses.
        var covered = _messages.MaxTs(roomId);
        var fetched = (covered is null || to > covered)
            && await _reader.CatchUpAsync(room, cancellationToken);

        // And the other end (docs/bugs/13). A question about last month against a room the
        // walk has not reached yet used to be answered "nothing was written" — coverage simply
        // began later than the range, and the reader only ever walked forward. Now it digs, on
        // a budget of its own: a person is waiting, which is what makes this different from the
        // watcher's background pace (SPEC §6, §11).
        //
        // Re-read first: the catch-up above may have moved synced_from on a room that had none.
        if (_rooms.Find(roomId) is { } caught && (caught.SyncedFrom is null || from < caught.SyncedFrom))
        {
            fetched |= await _reader.ReachBackAsync(caught, from, cancellationToken);
        }

        var source = fetched ? TranscriptSource.Server : TranscriptSource.Cache;

        var inRange = _messages.ForRoom(roomId)
            .Where(message => message.Ts >= from && message.Ts <= to)
            .ToList();

        // Re-read: the catch-up above moved checked_at and may have moved synced_from.
        room = _rooms.Find(roomId)!;

        return new RoomTranscript
        {
            RoomId = roomId,
            RoomName = room.DisplayName,
            Kind = room.Kind,
            Messages = inRange.TakeLast(limit).ToList(),
            AsOf = room.CheckedAt,
            Source = source,
            CoverageFrom = room.SyncedFrom,

            // SPEC §4, §11: the upper bound is the room's MAX(ts) and not the end of the
            // requested range, so an empty range inside covered history reads as "nothing was
            // written" rather than as "not downloaded".
            CoverageTo = _messages.MaxTs(roomId),
        };
    }

    /// <summary>
    /// <c>get_thread(tmid)</c> — the root of a thread and its replies (SPEC §11). The room is
    /// derived from the root, and the read then follows the same order as a read of that room
    /// (SPEC §6): inside the deduplication window the cache is the answer, outside it the tail
    /// is caught up first. A root that is not in the cache is refused, never answered with an
    /// empty thread.
    /// </summary>
    public async Task<RoomTranscript> GetThreadAsync(
        string tmid,
        CancellationToken cancellationToken = default)
    {
        // SPEC §6, §11: the caller names a tmid and nothing else, so the room comes off the root
        // itself. With no root there is no room to check the freshness of and no tail to catch
        // up — a refusal, because an empty transcript would read as "the thread has no replies".
        var root = _messages.Find(tmid) ?? throw new UnknownThreadRootException(tmid);

        // Delegated whole, exactly as get_history is: a thread is a read of the room its root
        // sits in, and a second freshness path here would be a second place for the window of
        // SPEC §6 to drift. The limit is the room's own — the thread is cut out afterwards, and
        // cutting the room first could drop replies older than its tail.
        var room = await _reader.GetHistoryAsync(root.RoomId, int.MaxValue, cancellationToken);

        return room with
        {
            // The root is one of the messages of the thread and not only the key to them
            // (SPEC §11); a room message belonging to no thread is not.
            Messages = room.Messages
                .Where(message => message.Id == tmid || message.Tmid == tmid)
                .ToList(),
        };
    }

    /// <summary>
    /// <c>search_messages(query, room?, limit)</c> over the cache (SPEC §4, §11). Case folding is
    /// .NET's, deleted messages stay in the answer with their mark, and freshness comes one entry
    /// per room the hits belong to.
    /// </summary>
    public Task<SearchResult> SearchMessagesAsync(
        string? query,
        string? roomId,
        int limit,
        string? author = null,
        IReadOnlyList<MentionsMeState>? mentions = null,
        CancellationToken cancellationToken = default)
    {
        // By id or by either name, the same as every other read path (SPEC §4): an agent takes a
        // name out of list_rooms and passes it back, and matching the id alone answered such a
        // call with "the watcher has not seen it" — which reads as "no such chat".
        var room = roomId is null
            ? null
            : RoomLookup.Find(_rooms, roomId) ?? throw new UnknownRoomException(roomId);

        // A room and a limit alone would be «последние N сообщений комнаты», which is what
        // get_history is for and answers better — it catches the tail up from the server first.
        // Refused rather than served, so the two operations never disagree about freshness.
        if (query is null && author is null && mentions is not { Count: > 0 })
        {
            throw new InvalidOperationException(
                "search_messages needs a query, an author or a mentions_me state; "
                + "for the tail of a room call get_history");
        }

        var hits = _messages.Search(query, room?.Id, author, mentions, limit);

        return Task.FromResult(new SearchResult
        {
            Messages = hits,

            // SPEC §11: one entry per room the answer touched. A search walks many rooms, and a
            // single as_of for such an answer would lie about the stalest of them.
            Rooms = hits
                .Select(message => message.RoomId)
                .Distinct(StringComparer.Ordinal)
                .Select(room => Freshness(room, TranscriptSource.Cache))
                .ToList(),
        });
    }

    /// <summary>
    /// <c>resolve_message(url_or_id)</c> in the order of SPEC §7: the cache by <c>_id</c>, then a
    /// quoting message's <c>attachments[].message_link</c>, then one <c>chat.getMessage</c>, and a
    /// refusal naming both possibilities when that answers 400.
    /// </summary>
    public async Task<ResolvedMessage> ResolveMessageAsync(
        string urlOrId,
        CancellationToken cancellationToken = default)
    {
        var messageId = MessageIdOf(urlOrId);

        // SPEC §7, step 1.
        if (_messages.Find(messageId) is { } cached)
        {
            return new ResolvedMessage
            {
                MessageId = messageId,
                RoomId = cached.RoomId,
                Author = cached.Author,
                Ts = cached.Ts,
                Text = cached.Text,

                // docs/bugs/24: a forward's body is a bare link, and what it forwards is the
                // answer the caller came for.
                Quote = cached.Quote,
                From = ResolvedFrom.Cache,
                Freshness = Freshness(cached.RoomId, TranscriptSource.Cache),
            };
        }

        // SPEC §7, step 2: the text travels inside the quoting message, which is what the
        // official client shows and what makes a link into an inaccessible room readable at all.
        if (_messages.FindQuoting(messageId) is { } quoting
            && ReadQuote(quoting, messageId) is { } quote)
        {
            return new ResolvedMessage
            {
                MessageId = messageId,

                // SPEC §11: the room the text came from is the room the quote was published in,
                // and that is deliberately not the room the link points at.
                RoomId = quoting.RoomId,
                Author = quote.Author,
                Ts = quote.Ts,
                Text = quote.Text,
                From = ResolvedFrom.Quote,
                Freshness = Freshness(quoting.RoomId, TranscriptSource.Cache),
            };
        }

        try
        {
            // SPEC §7, step 3: one request, on the chance that the room is ours and the message
            // simply has not been downloaded.
            var message = await _server.GetMessageAsync(messageId, cancellationToken);

            return new ResolvedMessage
            {
                MessageId = messageId,
                RoomId = message.RoomId,
                Author = message.Author,
                Ts = message.Ts,
                Text = message.Text,
                Quote = MessageQuote.Of(message.Raw),
                From = ResolvedFrom.Server,
                Freshness = Freshness(message.RoomId, TranscriptSource.Server),
            };
        }
        catch (RocketRequestFailed failure) when (failure.Status == 400)
        {
            // SPEC §7, step 4: a room we have no access to and an id that never existed both
            // answer 400, and only the errorType the server saw separates them — so the refusal
            // names both cases and guesses at neither.
            throw new MessageUnavailableException(messageId);
        }
    }

    /// <summary>
    /// Freshness of one room out of the cache. Costs no request: <c>checked_at</c>,
    /// <c>synced_from</c> and <c>MAX(ts)</c> are all already stored (SPEC §6).
    /// </summary>
    private RoomFreshness Freshness(string roomId, TranscriptSource source)
    {
        var room = _rooms.Find(roomId);

        return new RoomFreshness
        {
            RoomId = roomId,
            RoomName = room?.DisplayName,
            Kind = room?.Kind,
            AsOf = room?.CheckedAt,
            Source = source,
            CoverageFrom = room?.SyncedFrom,
            CoverageTo = _messages.MaxTs(roomId),
        };
    }

    /// <summary>
    /// The operation takes a link or a bare id (SPEC §11), and a Rocket.Chat link carries the
    /// message in <c>?msg=</c>. Anything without that parameter is already an id.
    /// </summary>
    private static string MessageIdOf(string urlOrId)
    {
        const string marker = "msg=";
        var at = urlOrId.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0)
        {
            return urlOrId;
        }

        var value = urlOrId[(at + marker.Length)..];
        var end = value.IndexOf('&', StringComparison.Ordinal);
        return end < 0 ? value : value[..end];
    }

    /// <summary>
    /// The quoted message out of the quoting one's <c>attachments[]</c> (SPEC §7). Read from
    /// <c>raw</c>, because that is the only place an attachment exists (SPEC §4). Returns
    /// <c>null</c> when the attachment carries no author or no text — then there is nothing to
    /// answer with and the walk goes on to <c>chat.getMessage</c>.
    /// </summary>
    private static (string Author, DateTimeOffset Ts, string Text)? ReadQuote(
        CachedMessage quoting,
        string messageId)
    {
        using var document = JsonDocument.Parse(quoting.Raw);
        if (!document.RootElement.TryGetProperty("attachments", out var attachments)
            || attachments.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var attachment in attachments.EnumerateArray())
        {
            if (Text(attachment, "message_link") is not { } link
                || !link.EndsWith($"msg={messageId}", StringComparison.Ordinal))
            {
                continue;
            }

            if (Text(attachment, "author_name") is not { } author || Text(attachment, "text") is not { } text)
            {
                continue;
            }

            // The attachment's ts is the quoted message's own; without it the only honest
            // fallback is the moment the quote itself was published.
            var ts = Text(attachment, "ts") is { } stamp ? RocketTime.ParseIso(stamp) : quoting.Ts;
            return (author, ts, text);
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
