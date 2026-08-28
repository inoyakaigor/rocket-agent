namespace RocketAgent.Core;

/// <summary>
/// The backwards walk over history — the only user of <c>*.history</c> (SPEC §6, §9).
/// Long-lived, because the round-robin position between rooms lives here and not in a column.
/// </summary>
public sealed class Backfiller
{
    private readonly IRocketServer _server;
    private readonly IRoomStore _rooms;
    private readonly IMessageStore _messages;
    private readonly FailurePolicy _failures;
    private readonly IClock _clock;
    private readonly WatcherSettings _settings;
    private readonly ILogSink _log;

    /// <summary>
    /// SPEC §9: the mark is computed on every write path, the walk included. A history row left
    /// at <c>mentions_me = 0</c> on a real mention would be a lie in the column that nothing
    /// surfaces. The same instance as the tail's, so <c>teams.list</c> stays at one request an
    /// hour (SPEC §5). Computing is not notifying: toasts and the classification queue are
    /// steps 5–7 and run only over the tail's new messages.
    /// </summary>
    private readonly MentionsMe _mentions;

    /// <summary>
    /// SPEC §8, §9 step 6: attachments are registered on every write path, and downloaded only
    /// where the message concerns the user. One shared instance with the other writer, for the
    /// same reason as the mark above.
    /// </summary>
    private readonly FileSync _files;

    public Backfiller(
        IRocketServer server,
        IRoomStore rooms,
        IMessageStore messages,
        FailurePolicy failures,
        IClock clock,
        WatcherSettings settings,
        ILogSink log,
        MentionsMe mentions,
        FileSync files)
    {
        _server = server;
        _rooms = rooms;
        _messages = messages;
        _failures = failures;
        _clock = clock;
        _settings = settings;
        _log = log;
        _mentions = mentions;
        _files = files;
    }

    /// <summary>
    /// Spends this tick's page budget: <c>backfill_pages</c> pages in total for all rooms,
    /// walking rooms with <c>depth IN ('recent','full')</c> and <c>backfill_done = 0</c>
    /// round-robin — one page per room per tick.
    /// </summary>
    public async Task RunTickAsync(CancellationToken cancellationToken = default)
    {
        for (var page = 0; page < _settings.BackfillPages; page++)
        {
            var room = NextRoom();
            if (room is null)
            {
                return;
            }

            try
            {
                await WalkOnePageAsync(room, cancellationToken);
                _failures.RoomSucceeded(room.Id);
            }
            catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
            {
                // SPEC §5, §6, §12.3: the page is skipped and nothing is written — neither
                // synced_from nor backfill_done moves, because the only end-of-history signal is
                // a short page and an error is not one.
                await _failures.RoomFailedAsync(room.Id, failure, cancellationToken);
            }
        }
    }

    /// <summary>
    /// The queue is derived from the data instead of being stored: rooms whose
    /// <c>synced_from</c> is empty first (the walk has not started), then by
    /// <c>synced_from</c> from the latest to the earliest — the room that has advanced least
    /// goes first. A room that got its page moves its own <c>synced_from</c> back and lands at
    /// the end of the queue by itself, so no traversal cursor has to survive a restart (SPEC §6).
    /// </summary>
    private Room? NextRoom() =>
        _rooms.All()
            // SPEC §4, §9: 'ignore' is never polled anywhere, and an inaccessible room drops
            // out of the walk. SPEC §6, §9: 'unset' and 'none' have nowhere to walk and nothing
            // to stop on — in the rotation they would eat the single page per tick forever.
            .Where(r => r.Attention != RoomAttention.Ignore && r.Accessible)
            .Where(r => r.Depth is RoomDepth.Recent or RoomDepth.Full && !r.BackfillDone)
            .OrderBy(r => r.SyncedFrom.HasValue)
            .ThenByDescending(r => r.SyncedFrom)
            .FirstOrDefault();

    /// <summary>
    /// One page: <c>*.history?roomId=&amp;latest=&lt;synced_from&gt;&amp;count=200&amp;showThreadMessages=true</c>.
    /// <c>checked_at</c> is deliberately not touched — it marks how fresh the tail is (SPEC §6),
    /// and the walk does not read the tail.
    /// </summary>
    private async Task WalkOnePageAsync(Room room, CancellationToken cancellationToken)
    {
        var page = await _server.GetHistoryAsync(
            room.Id,
            room.Kind,
            room.SyncedFrom,
            RocketLimits.HistoryPageCount,
            cancellationToken);

        foreach (var message in page.Messages)
        {
            var row = await _mentions.UpsertAsync(message, room, cancellationToken);

            // SPEC §8: the walk registers attachments too — a history row whose file was
            // never even listed is a gap nothing surfaces.
            await _files.WriteAsync(row, cancellationToken);
        }

        // SPEC §12.2: the page arrives newest first, so the new lower bound of coverage is the
        // ts of its last element. An empty page moves no boundary.
        var syncedFrom = page.Messages.Count == 0 ? room.SyncedFrom : page.Messages[^1].Ts;

        // SPEC §6, §12.3: there is no total and no next-page flag — a short page is the only
        // end-of-history signal. For 'recent' the stop is counted in walk pages, and with
        // recent_depth == count == 200 that is exactly one page, whatever the cache holds.
        var done = page.Messages.Count < RocketLimits.HistoryPageCount || room.Depth == RoomDepth.Recent;

        _rooms.Save(room with { SyncedFrom = syncedFrom, BackfillDone = done });

        if (done)
        {
            _log.Write(LogLevel.Info, $"room {room.Id} backfill closed at {Describe(syncedFrom)}");
        }
    }

    private static string Describe(DateTimeOffset? value) =>
        value is null ? "-" : RocketTime.ToIso(value.Value);
}
