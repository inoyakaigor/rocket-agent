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
    /// The page itself (SPEC §6). Shared with the reader, which walks the same way on demand —
    /// what differs here is only the budget and the rotation between rooms (SPEC §9, §11).
    /// </summary>
    private readonly HistoryWalk _walk;

    public Backfiller(
        IRocketServer server,
        IRoomStore rooms,
        IMessageStore messages,
        FailurePolicy failures,
        IClock clock,
        WatcherSettings settings,
        ILogSink log,
        HistoryWalk walk)
    {
        _server = server;
        _rooms = rooms;
        _messages = messages;
        _failures = failures;
        _clock = clock;
        _settings = settings;
        _log = log;
        _walk = walk;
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
                await _walk.OnePageAsync(room, cancellationToken);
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


}
