namespace RocketAgent.Core;

/// <summary>
/// The read path: cache first, then a freshness check (SPEC §6), and — when the range asked for
/// reaches further back than the cache goes — a bounded walk backwards (SPEC §11, docs/bugs/13).
/// </summary>
public sealed class RoomReader
{
    private readonly IRoomStore _rooms;
    private readonly IMessageStore _messages;
    private readonly TailSync _tail;
    private readonly HistoryWalk _walk;
    private readonly IRocketServer _server;
    private readonly RoomNames _names;
    private readonly IClock _clock;
    private readonly WatcherSettings _settings;

    public RoomReader(
        IRoomStore rooms,
        IMessageStore messages,
        TailSync tail,
        IClock clock,
        WatcherSettings settings,
        HistoryWalk walk,
        IRocketServer server,
        RoomNames names)
    {
        _rooms = rooms;
        _messages = messages;
        _tail = tail;
        _walk = walk;
        _server = server;
        _names = names;
        _clock = clock;
        _settings = settings;
    }

    /// <summary>
    /// Returns the cache; catches the tail up first when <c>checked_at</c> is older than
    /// <c>now - freshness_seconds</c>. A room with <see cref="RoomAttention.Ignore"/> is
    /// answered from cache without touching the server, and a room absent from
    /// <c>rooms</c> does not exist for reading at all.
    /// </summary>
    public async Task<RoomTranscript> GetHistoryAsync(
        string roomId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var room = await RequireAsync(roomId, cancellationToken);
        roomId = room.Id;
        var source = await CatchUpAsync(room, cancellationToken)
            ? TranscriptSource.Server
            : TranscriptSource.Cache;

        var cached = _messages.ForRoom(roomId);

        return new RoomTranscript
        {
            RoomId = roomId,

            // SPEC §4, §11: the display name is the only name the human knows, and it is what
            // the transcript header is built from.
            RoomName = room.Fname ?? room.Name,
            Kind = room.Kind,
            Messages = cached.TakeLast(limit).ToList(),

            // SPEC §6, §11: staleness and an uncovered range must never be invisible.
            AsOf = room.CheckedAt,
            Source = source,
            CoverageFrom = room.SyncedFrom,
            CoverageTo = cached.Count == 0 ? null : cached[^1].Ts,
        };
    }

    /// <summary>
    /// The room this name or id refers to, asking the server about it when the cache has never
    /// heard of it (SPEC §5, §6, docs/bugs/13).
    ///
    /// <c>rooms.get</c> used to be marked watcher-only, and the consequence was concrete: a room
    /// the watcher had never seen could not be read from Claude Desktop at all — not because the
    /// user lacks access to it, but because our own table had no row. In the user's model the
    /// database is a cache, and a cache miss means one more request, not a refusal.
    ///
    /// The whole list is asked for, without <c>updatedSince</c>, because that is the only way to
    /// learn about a room nobody told us about — and once, since the room is registered
    /// afterwards. Names come with it: <c>rooms.get</c> gives a direct message neither
    /// <c>name</c> nor <c>fname</c> (SPEC §12.13), so a room written from it alone would be
    /// stored under its id and stay unfindable by the only name a person knows.
    ///
    /// Still a refusal when the server does not list it either — that is a room the user has no
    /// access to, and an empty transcript would read as "nobody wrote there".
    /// </summary>
    public async Task<Room> RequireAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (RoomLookup.Find(_rooms, roomId) is { } known)
        {
            return known;
        }

        await _names.RefreshAsync(cancellationToken);
        var listed = await _server.GetRoomsAsync(null, cancellationToken);

        foreach (var raw in listed.Update)
        {
            var info = _names.Named(raw);

            // SPEC §9: a room with an unknown t is not written at all — its history endpoint
            // cannot be guessed, so a row for it is a row nothing can be read from.
            if (_rooms.Find(info.Id) is null && RoomKinds.TryParse(info.Kind, out _))
            {
                // SPEC §6: watermarks start at "now", so a freshly registered room is fit for
                // the tail immediately and its history is dug on demand, like any other.
                _tail.RegisterRoom(info);
            }
        }

        return RoomLookup.Find(_rooms, roomId) ?? throw new UnknownRoomException(roomId);
    }

    /// <summary>
    /// Brings the room's tail up to date if it is stale, and says whether it went to the server.
    ///
    /// Public because the range read of SPEC §11 needs the same decision: "today" is a closed
    /// range whose upper bound is now, and answering it out of a stale cache returns an empty
    /// transcript while the messages sit on the server. One implementation, so the freshness
    /// window of §6 cannot drift between the two readings.
    /// </summary>
    public async Task<bool> CatchUpAsync(Room room, CancellationToken cancellationToken = default)
    {
        // SPEC §6: an ignored room is not caught up — the ban is policy, not a watcher detail,
        // otherwise one question from the agent would walk around it.
        if (room.Attention == RoomAttention.Ignore || IsFresh(room))
        {
            return false;
        }

        await _tail.SyncRoomAsync(room.Id, cancellationToken);
        return true;
    }

    /// <summary>
    /// Walks history backwards until coverage reaches <paramref name="until"/>, and says whether
    /// it went to the server at all (SPEC §6, §11, docs/bugs/13).
    ///
    /// This is the half of the client that used to belong to the watcher alone, and the reason
    /// it moved is what the user asks for: «в прошлом месяце писали о чём-то таком, проверь чат
    /// и треды в нём». Against a room the watcher had not dug through yet, that question had no
    /// answer at all — coverage began wherever the background walk happened to have reached, and
    /// the reader only ever walked forward.
    ///
    /// Three things stop it, and all three are honest endings rather than errors:
    /// <list type="bullet">
    /// <item>coverage reached the asked-for moment — the answer is complete;</item>
    /// <item><c>reader_max_pages</c> is spent — the answer is short, and the coverage bounds it
    /// carries say so (SPEC §11), which is the whole reason those bounds are in every answer;</item>
    /// <item>history ended — there is nothing older, and the room is marked done.</item>
    /// </list>
    ///
    /// An ignored room is not walked, by the same rule that keeps it out of the tail: the ban is
    /// policy and not a watcher detail (SPEC §6).
    /// </summary>
    public async Task<bool> ReachBackAsync(
        Room room,
        DateTimeOffset until,
        CancellationToken cancellationToken = default)
    {
        if (room.Attention == RoomAttention.Ignore)
        {
            return false;
        }

        var walked = false;

        for (var page = 0; page < _settings.ReaderMaxPages; page++)
        {
            // A room whose walk is closed has nothing older to offer, and one already covering
            // the moment has nothing to fetch. Checked before each page and not once: both
            // become true *because* of the page just walked.
            if (room.BackfillDone || room.SyncedFrom is { } from && from <= until)
            {
                break;
            }

            room = await _walk.OnePageAsync(room, cancellationToken);
            walked = true;
        }

        return walked;
    }

    /// <summary>
    /// SPEC §6: <c>freshness_seconds</c> is a deduplication window, not a cache policy — it
    /// exists so a burst of parallel tool calls in one agent turn is not five identical requests.
    /// </summary>
    private bool IsFresh(Room room) =>
        room.CheckedAt is { } checkedAt
        && checkedAt > _clock.UtcNow - TimeSpan.FromSeconds(_settings.FreshnessSeconds);
}
