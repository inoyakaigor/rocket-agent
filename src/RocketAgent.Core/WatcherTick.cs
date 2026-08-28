namespace RocketAgent.Core;

/// <summary>One pass of the watcher loop (SPEC §9).</summary>
public sealed class WatcherTick : IWatcherTick
{
    private readonly IRocketServer _server;
    private readonly IRoomStore _rooms;
    private readonly TailSync _tail;
    private readonly Backfiller _backfill;
    private readonly FailurePolicy _failures;
    private readonly IClock _clock;
    private readonly WatcherSettings _settings;
    private readonly ILogSink _log;

    /// <summary>
    /// Step 7 of SPEC §9. Required and not optional: SPEC §10 makes the <c>[agent]</c> section
    /// mandatory, so a watcher assembled without a pipeline is a watcher that quietly does half
    /// its job — the tail would keep filling the cache and nothing would ever be classified.
    /// </summary>
    private readonly AgentPipeline _agents;

    /// <summary>
    /// Rooms that arrived in <c>remove[]</c> and have not shown up again since. SPEC §4 allows
    /// no column that is not needed by the schema it spells out, and the same reasoning that
    /// keeps the refusal count out of the table keeps this out of it: the fact is only needed
    /// between the tick a room disappeared in and the tick it comes back in. The price is that a
    /// restart forgets it — a room that disappeared while the watcher was down and came back
    /// afterwards keeps <c>accessible = 0</c>.
    /// </summary>
    private readonly HashSet<string> _disappeared = new(StringComparer.Ordinal);

    public WatcherTick(
        IRocketServer server,
        IRoomStore rooms,
        TailSync tail,
        Backfiller backfill,
        FailurePolicy failures,
        IClock clock,
        WatcherSettings settings,
        ILogSink log,
        AgentPipeline agents)
    {
        _server = server;
        _rooms = rooms;
        _tail = tail;
        _backfill = backfill;
        _failures = failures;
        _clock = clock;
        _settings = settings;
        _log = log;
        _agents = agents;
    }

    /// <summary>
    /// <c>rooms.get?updatedSince=max(server_updated_at)</c>, then both delta chains for every
    /// changed room with <c>attention != 'ignore'</c> and <c>accessible = 1</c>, then one
    /// global backfill budget.
    ///
    /// The tick queues runs and does not carry them out. SPEC §9 asks step 7 for the queueing
    /// alone, and the two are separate on purpose: a tick that also waited for the agents would
    /// tie <c>poll_seconds</c> to how long <c>claude -p</c> takes, and a room whose agent is
    /// slow would stop the rooms behind it from being read at all. Carrying the queue out is
    /// <see cref="AgentPipeline.RunPendingAsync"/>, started by the host beside the loop.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        // SPEC §12.16, §12.18: change detection is built on the room's _updatedAt, never on lm —
        // lm ignores thread replies and edits. On the first run there are no rooms, so
        // updatedSince is not sent at all and rooms.get fills the table (SPEC §9).
        var updatedSince = _rooms.All().Max(r => r.ServerUpdatedAt);
        var rooms = await _server.GetRoomsAsync(updatedSince, cancellationToken);

        // SPEC §4: remove[] is read before update[], so a room that left and came back inside one
        // answer still counts as having been gone.
        foreach (var goneId in rooms.Removed)
        {
            _disappeared.Add(goneId);
        }

        foreach (var info in rooms.Update)
        {
            var room = Accept(info);
            if (room is null)
            {
                continue;
            }

            // SPEC §9: a room with attention='ignore' is never polled, whatever its depth, and a
            // room that lost access drops out of steps 2–3.
            if (room.Attention == RoomAttention.Ignore || !room.Accessible)
            {
                continue;
            }

            try
            {
                var arrived = await _tail.SyncRoomAsync(room.Id, cancellationToken);

                // SPEC §5: only consecutive refusals count, so an answer ends the room's run.
                _failures.RoomSucceeded(room.Id);

                // SPEC §9, step 7: only the tail's new messages, and of those only the personal
                // ones — Enqueue drops the rest. History raised by the backwards walk queues
                // nothing, which is why this stands here and not inside the writers.
                Enqueue(arrived);
            }
            catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
            {
                // SPEC §5: the tick over this room is skipped and the loop goes on. A burst of
                // 429 on a noisy minute must not stop the rooms behind it — and no watermark
                // moves, because nothing was written.
                await _failures.RoomFailedAsync(room.Id, failure, cancellationToken);
            }
        }

        // SPEC §6, §9: backfill_pages pages per tick for all rooms at once, and the tail above
        // does not spend that budget — it reacts to real activity instead of digging history.
        await _backfill.RunTickAsync(cancellationToken);
    }

    /// <summary>
    /// Step 7 of SPEC §9: the messages that concern the user personally go into the
    /// classification queue as <c>pending</c>. The filter itself lives in
    /// <see cref="AgentPipeline.Enqueue"/> — one place decides what a run is raised on, so the
    /// tick cannot drift from the rule by reading the mark differently.
    /// </summary>
    private void Enqueue(IReadOnlyList<CachedMessage> arrived)
    {
        foreach (var message in arrived)
        {
            if (_agents.Enqueue(message) is { } run)
            {
                _log.Write(LogLevel.Info, $"message {message.Id} queued for classification as run {run.Id}");
            }
        }
    }

    /// <summary>
    /// Brings the <c>rooms</c> row in line with what <c>rooms.get</c> just said. Returns
    /// <c>null</c> for a room the client cannot handle at all.
    /// </summary>
    private Room? Accept(RoomInfo info)
    {
        // SPEC §4: accessible goes back to one only for a room that first disappeared from
        // rooms.get and then showed up again. Plain presence does not restore it — the rare loss
        // of access keeps membership and only takes the read right away, so such a room goes on
        // arriving in update[] every tick, and "present => accessible = 1" would give an endless
        // cycle of clearing and restoring the flag: exactly the one guaranteed-wrong request a
        // minute the flag exists to remove. The fact is spent on the first sight of the room,
        // whatever is then done with it, so no stale entry is left for a later tick to act on.
        var cameBack = _disappeared.Remove(info.Id);

        var known = _rooms.Find(info.Id);
        if (known is null)
        {
            if (!RoomKinds.TryParse(info.Kind, out _))
            {
                // SPEC §9: a room with an unknown t is not written to rooms at all — only a log
                // line, because its history endpoint cannot be guessed and a row nothing can be
                // read from is useless.
                _log.Write(LogLevel.Warning, $"room {info.Id} has an unknown t '{info.Kind}', skipped");
                return null;
            }

            return _tail.RegisterRoom(info);
        }

        if (cameBack)
        {
            // SPEC §4, §5: the refusal run starts over, or a count still standing at three would
            // clear the flag again on the very next refusal.
            _failures.RoomCameBack(info.Id);
        }

        var updated = known with
        {
            Name = info.Name,
            Fname = info.Fname,
            ServerUpdatedAt = info.UpdatedAt,

            // SPEC §9: restored here rather than on the next tick, so the room that came back is
            // polled in this very tick instead of staying silent for one more minute.
            Accessible = known.Accessible || cameBack,
        };

        _rooms.Save(updated);
        return updated;
    }
}
