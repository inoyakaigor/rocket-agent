namespace RocketAgent.Core;

/// <summary>
/// One page of history, walked backwards — the only user of <c>*.history</c> (SPEC §6).
///
/// Its own class because both binaries walk now. The watcher walks on a budget per tick, in
/// round-robin over rooms, in the background (<see cref="Backfiller"/>); the reader walks on
/// demand, for one room, with a person waiting at the other end (SPEC §11). What they share is
/// exactly this: ask for a page older than the room's lower bound, write what came back, and
/// move the bound. Two copies of that would be two answers to where coverage begins.
/// </summary>
public sealed class HistoryWalk
{
    private readonly IRocketServer _server;
    private readonly IRoomStore _rooms;
    private readonly ILogSink _log;

    /// <summary>
    /// SPEC §9: the mark is computed on every write path, the walk included. A history row left
    /// at <c>mentions_me = 0</c> on a real mention would be a lie in the column that nothing
    /// surfaces. Computing is not notifying: toasts and the classification queue are steps 5–7
    /// and run only over the tail's new messages.
    /// </summary>
    private readonly MentionsMe _mentions;

    /// <summary>
    /// SPEC §8, §9 step 6: attachments are registered on every write path, and downloaded only
    /// where the message concerns the user.
    /// </summary>
    private readonly FileSync _files;

    public HistoryWalk(
        IRocketServer server,
        IRoomStore rooms,
        ILogSink log,
        MentionsMe mentions,
        FileSync files)
    {
        _server = server;
        _rooms = rooms;
        _log = log;
        _mentions = mentions;
        _files = files;
    }

    /// <summary>
    /// One page: <c>*.history?roomId=&amp;latest=&lt;synced_from&gt;&amp;count=200&amp;showThreadMessages=true</c>,
    /// written to the cache with the room's lower bound moved to match.
    ///
    /// <c>checked_at</c> is deliberately not touched — it marks how fresh the tail is (SPEC §6),
    /// and the walk does not read the tail.
    ///
    /// Returns the room as it now stands. <c>BackfillDone</c> on it says history ended: SPEC
    /// §6, §12.3 give no total and no next-page flag, so a short page is the only signal there
    /// is. The caller decides what to do with that — the watcher drops the room out of its
    /// rotation, the reader stops spending its budget.
    /// </summary>
    public async Task<Room> OnePageAsync(Room room, CancellationToken cancellationToken = default)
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

        // SPEC §6, §12.3: a short page is the only end-of-history signal. For 'recent' the stop
        // is counted in walk pages, and with recent_depth == count == 200 that is exactly one
        // page, whatever the cache holds.
        var done = page.Messages.Count < RocketLimits.HistoryPageCount || room.Depth == RoomDepth.Recent;

        var walked = room with { SyncedFrom = syncedFrom, BackfillDone = done };
        _rooms.Save(walked);

        if (done)
        {
            _log.Write(
                LogLevel.Info,
                $"room {room.Id} backfill closed at {(syncedFrom is null ? "-" : RocketTime.ToIso(syncedFrom.Value))}");
        }

        return walked;
    }
}
