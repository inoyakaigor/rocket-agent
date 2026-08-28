namespace RocketAgent.Core;

/// <summary>
/// The tail: the two delta chains of <c>chat.syncMessages</c> (SPEC §6).
/// <c>*.history</c> never participates here.
/// </summary>
public sealed class TailSync
{
    private readonly IRocketServer _server;
    private readonly IRoomStore _rooms;
    private readonly IMessageStore _messages;
    private readonly IClock _clock;
    private readonly WatcherSettings _settings;
    private readonly ILogSink _log;

    /// <summary>
    /// Step 4 of SPEC §9. Injected rather than built here: SPEC §9 requires the mark on every
    /// write path, so the backwards walk needs the same instance, and one shared
    /// <see cref="MyTeams"/> behind it keeps <c>teams.list</c> at one request an hour — SPEC §5
    /// prices the hourly tick at one extra request, not one per writer.
    /// </summary>
    private readonly MentionsMe _mentions;

    /// <summary>
    /// SPEC §8, §9 step 6: attachments are registered on every write path, and downloaded only
    /// where the message concerns the user. One shared instance with the other writer, for the
    /// same reason as the mark above.
    /// </summary>
    private readonly FileSync _files;

    public TailSync(
        IRocketServer server,
        IRoomStore rooms,
        IMessageStore messages,
        IClock clock,
        WatcherSettings settings,
        ILogSink log,
        MentionsMe mentions,
        FileSync files)
    {
        _server = server;
        _rooms = rooms;
        _messages = messages;
        _clock = clock;
        _settings = settings;
        _log = log;
        _mentions = mentions;
        _files = files;
    }

    /// <summary>
    /// Catches the room's tail up: the UPDATED chain every time, the DELETED chain no more
    /// often than <c>deletes_minutes</c>. Pages are followed by <c>cursor.next</c> until it
    /// is empty; each chain's watermark moves to <c>max(_updatedAt)</c> of what arrived.
    /// A room with <see cref="RoomAttention.Ignore"/> is not touched at all.
    ///
    /// Hands back the messages that were actually inserted — the ones whose <c>_id</c> the
    /// <c>messages</c> table did not hold before. SPEC §9 draws steps 5–7 over exactly that set
    /// and not over everything the delta carried: "новое" is an insert and never an update, so
    /// an edit of an old message raises neither a toast nor a run, even when the edit is what
    /// added the mention. Reported and not acted on here: this class writes the cache, and who
    /// is told about a new message is a decision of the watcher loop (SPEC §9) — the reader
    /// catches tails up too, and it queues nothing.
    /// </summary>
    public async Task<IReadOnlyList<CachedMessage>> SyncRoomAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        var room = _rooms.Find(roomId);
        if (room is null)
        {
            // SPEC §6: the set of rooms is decided by rooms.get, which only the watcher may call.
            throw new InvalidOperationException($"room '{roomId}' is unknown, the watcher has not seen it yet");
        }

        if (room.Attention == RoomAttention.Ignore)
        {
            // SPEC §4, §6: not read at all — no requests, no cache writes. The ban lives at
            // policy level, not only in the watcher.
            return [];
        }

        var now = _clock.UtcNow;
        var (updatesMs, inserted) = await RunUpdatedChainAsync(room, cancellationToken);
        var deletesMs = IsDeletesChainDue(room, now)
            ? await RunDeletedChainAsync(room, now, cancellationToken)
            : room.SyncedDeletesMs;

        // SPEC §6: synced_from is not touched here. A delta message older than our coverage is
        // written, but the boundary stays an honest "everything is here" guarantee.
        _rooms.Save(room with
        {
            SyncedUpdatesMs = updatesMs,
            SyncedDeletesMs = deletesMs,
            CheckedAt = now,
        });

        return inserted;
    }

    /// <summary>
    /// Registers a room seen in <c>rooms.get</c> for the first time. Both millisecond
    /// watermarks start at "now" — never at zero (SPEC §6).
    /// </summary>
    public Room RegisterRoom(RoomInfo info)
    {
        if (!RoomKinds.TryParse(info.Kind, out var kind))
        {
            throw new InvalidOperationException($"room '{info.Id}' has an unknown t '{info.Kind}'");
        }

        // SPEC §6: zero would send the chain off to dig the room out from the beginning of
        // time; the volume of the download is set by the depth policy, not by where the delta
        // happened to start. A new room therefore also runs no DELETED chain in its first
        // hour — nothing older than the watermark can be in the cache yet.
        var nowMs = RocketTime.ToUnixMs(_clock.UtcNow);

        var room = new Room
        {
            Id = info.Id,
            Kind = kind,
            Name = info.Name,
            Fname = info.Fname,
            ServerUpdatedAt = info.UpdatedAt,
            SyncedUpdatesMs = nowMs,
            SyncedDeletesMs = nowMs,

            // SPEC §6: direct messages are the one exception to 'unset' — their whole history
            // is the most valuable part of the archive and costs ~63 pages in total.
            Depth = kind == RoomKind.Direct ? RoomDepth.Full : RoomDepth.Unset,
        };

        _rooms.Save(room);
        _log.Write(LogLevel.Info, $"room {room.Id} registered as {info.Kind}, depth {room.Depth}");
        return room;
    }

    /// <summary>
    /// <c>updated[]</c> is "created or edited" with a full set of fields (SPEC §12.12), so the
    /// watermark follows <c>max(_updatedAt)</c> of what arrived — not the last element of the
    /// page, and not the server cursor, which would not survive a break mid-chain.
    /// </summary>
    private async Task<(long Watermark, IReadOnlyList<CachedMessage> Inserted)> RunUpdatedChainAsync(
        Room room,
        CancellationToken cancellationToken)
    {
        var watermark = room.SyncedUpdatesMs;
        var next = room.SyncedUpdatesMs;
        var inserted = new List<CachedMessage>();

        while (true)
        {
            var page = await _server.SyncMessagesAsync(
                room.Id,
                SyncChain.Updated,
                next,
                RocketLimits.SyncPageCount,
                cancellationToken);

            foreach (var message in page.Updated)
            {
                // SPEC §9: asked before the write, because after it every message looks like one
                // the table already had. The delta itself does not tell a created message from
                // an edited one (SPEC §12.12), and the absence of the row is the only evidence
                // there is.
                var isNew = _messages.Find(message.Id) is null;

                // SPEC §6, §9: mentions_me is one of the columns the upsert writes, and it is
                // recomputed for the version that has just arrived — the delta does not tell a
                // new message from an edited one, so an edit that added a mention must not leave
                // the row on the answer computed for its previous version.
                var row = await _mentions.UpsertAsync(message, room, cancellationToken);

                // SPEC §8, §9 step 6: attachments are registered on the same write, and the
                // download follows the mark the row just got.
                await _files.WriteAsync(row, cancellationToken);
                watermark = Math.Max(watermark, RocketTime.ToUnixMs(message.UpdatedAt));

                if (isNew)
                {
                    inserted.Add(row);
                }
            }

            if (page.NextMs is null)
            {
                return (watermark, inserted);
            }

            next = page.NextMs.Value;
        }
    }

    /// <summary>
    /// <c>deleted[]</c> carries only <c>{ _id, _deletedAt }</c>, so a message missing from the
    /// cache is simply skipped — there is no text to build a row from (SPEC §6).
    /// </summary>
    private async Task<long> RunDeletedChainAsync(Room room, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var next = room.SyncedDeletesMs;

        while (true)
        {
            var page = await _server.SyncMessagesAsync(
                room.Id,
                SyncChain.Deleted,
                next,
                RocketLimits.SyncPageCount,
                cancellationToken);

            foreach (var reference in page.Deleted)
            {
                _messages.MarkDeleted(reference.Id);
            }

            if (page.NextMs is null)
            {
                // SPEC §6: an exhausted chain — empty or not — means "nothing was deleted up to
                // now", which is true, and the watermark doubles as the mark of the last check.
                return RocketTime.ToUnixMs(now);
            }

            next = page.NextMs.Value;
        }
    }

    /// <summary>
    /// SPEC §6: the DELETED chain runs no more often than <c>deletes_minutes</c>. No column for
    /// "when we last checked" is needed — its own watermark is that mark.
    /// </summary>
    private bool IsDeletesChainDue(Room room, DateTimeOffset now) =>
        now - RocketTime.FromUnixMs(room.SyncedDeletesMs) >= TimeSpan.FromMinutes(_settings.DeletesMinutes);
}
