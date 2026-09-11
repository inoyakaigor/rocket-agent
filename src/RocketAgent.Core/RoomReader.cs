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
    private readonly IClock _clock;
    private readonly WatcherSettings _settings;

    public RoomReader(
        IRoomStore rooms,
        IMessageStore messages,
        TailSync tail,
        IClock clock,
        WatcherSettings settings,
        HistoryWalk walk)
    {
        _rooms = rooms;
        _messages = messages;
        _tail = tail;
        _walk = walk;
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
        var room = RoomLookup.Find(_rooms, roomId);
        if (room is null)
        {
            // SPEC §6: the set of rooms is decided by rooms.get, which the reader may not call,
            // so it can neither create a room nor initialise its watermarks. A refusal and never
            // an empty transcript, which would read as "nobody wrote there".
            throw new UnknownRoomException(roomId);
        }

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
