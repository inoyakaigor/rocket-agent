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
    /// SPEC §4, §5: the two names of a room. Refreshed once at the head of the tick, so a
    /// room that appears in this very answer is written with its name and not with its id.
    /// </summary>
    private readonly RoomNames _names;

    /// <summary>Which tick this is. Readable in the log, and that is its whole job (SPEC §2).</summary>
    private int _ticks;

    /// <summary>
    /// Step 7 of SPEC §9. Required and not optional: SPEC §10 makes the <c>[agent]</c> section
    /// mandatory, so a watcher assembled without a pipeline is a watcher that quietly does half
    /// its job — the tail would keep filling the cache and nothing would ever be classified.
    /// </summary>
    private readonly AgentPipeline _agents;

    /// <summary>
    /// Step 5 of SPEC §9 — the toast on a new message that concerns the user, raised without
    /// waiting for the agent. Optional at this assembly point and never optional at the
    /// composition root: a tick put together without a notifier simply posts nothing, which is a
    /// watcher doing half of step 5 in silence.
    /// </summary>
    private readonly INotifier? _notifier;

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
        RoomNames names,
        AgentPipeline agents,
        INotifier? notifier = null)
    {
        _names = names;
        _notifier = notifier;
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
        // SPEC §2: everything this tick causes is marked with it — both delta chains, the
        // backwards walk, and the line naming the run it queued. What the run itself logs later
        // is marked by the run, because §9 lets it outlive this scope.
        using var reason = Trace.Begin($"tick={++_ticks}");

        // SPEC §12.16, §12.18: change detection is built on the room's _updatedAt, never on lm —
        // lm ignores thread replies and edits. On the first run there are no rooms, so
        // updatedSince is not sent at all and rooms.get fills the table (SPEC §9).
        var updatedSince = _rooms.All().Max(r => r.ServerUpdatedAt);

        // SPEC §5: before the rooms, because every room below is written with the names this
        // brings back. Its own watermark, so the answer is a delta and not all 195 subscriptions
        // once a minute.
        await _names.RefreshAsync(cancellationToken);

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

                // SPEC §9, step 5: the toast goes up before step 7 and without waiting for
                // the agent — the human is told at once and the classifier takes as long as it
                // takes.
                // SPEC §9: the window of steps 5 and 7. Applied once, to what the tail brought
                // back, so the toast and the run can never disagree about what counts as recent.
                var recent = arrived.Where(Recent).ToList();

                Announce(room, recent);

                // SPEC §9, step 7: only the tail's new messages, and of those only the personal
                // ones — Enqueue drops the rest. History raised by the backwards walk queues
                // nothing, which is why this stands here and not inside the writers.
                Enqueue(room, recent);
            }
            catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
            {
                // SPEC §5: the tick over this room is skipped and the loop goes on. A burst of
                // 429 on a noisy minute must not stop the rooms behind it — and no watermark
                // moves, because nothing was written.
                await _failures.RoomFailedAsync(room.Id, failure, cancellationToken);
            }
        }

        // SPEC §9: the other half of step 7 — a personal room that has gone quiet. Outside the
        // loop above on purpose: silence means nothing arrived, so the room this is about is
        // exactly the one the delta of rooms.get does not mention.
        EnqueueSettled();

        // SPEC §6, §9: backfill_pages pages per tick for all rooms at once, and the tail above
        // does not spend that budget — it reacts to real activity instead of digging history.
        await _backfill.RunTickAsync(cancellationToken);
    }

    /// <summary>
    /// Whether a message is recent enough to interrupt somebody about (SPEC §3, §9).
    ///
    /// The watcher catching its tail up after being off hands back everything since its
    /// watermark, and a reaction on an old thread root hands the root back as new. Both are
    /// caught here, and only here: the cache keeps them either way.
    /// </summary>
    private bool Recent(CachedMessage message) =>
        _clock.UtcNow - message.Ts < TimeSpan.FromMinutes(_settings.NotifyMaxAgeMinutes);

    /// <summary>
    /// Step 5 of SPEC §9: one toast per new message that concerns the user personally, raised
    /// straight from the tail and never from the backwards walk — history that was dug up
    /// raises nothing, it only lands in the cache with the right mark (SPEC §9).
    ///
    /// <see cref="MentionsMeState.Everyone"/> raises none: <c>@all</c> is answered by the room's
    /// summary (SPEC §10), and a toast per announcement per channel is exactly the noise the
    /// three states exist to keep out.
    /// </summary>
    private void Announce(Room room, IReadOnlyList<CachedMessage> arrived)
    {
        if (_notifier is null)
        {
            return;
        }

        foreach (var message in arrived.Where(m => m.MentionsMe == MentionsMeState.Personal))
        {
            // SPEC §2: posting costs nothing and starts nothing — the system tool is reached by
            // the host beside the loop, so a slow toast cannot push the next rooms.get out.
            _notifier.Post(Notification.About(room, message.Text, NotificationKind.Message));
        }
    }

    /// <summary>
    /// Step 7 of SPEC §9: the messages that concern the user personally go into the
    /// classification queue as <c>pending</c>. The filter itself lives in
    /// <see cref="AgentPipeline.Enqueue"/> — one place decides what a run is raised on, so the
    /// tick cannot drift from the rule by reading the mark differently.
    /// </summary>
    /// <summary>
    /// Step 7 of SPEC §9 for a personal room: one run per conversation, once the room has been
    /// quiet for <c>silence_minutes</c>. The rule itself lives in
    /// <see cref="AgentPipeline.EnqueueSettled"/> — the tick only says when to ask.
    /// </summary>
    private void EnqueueSettled()
    {
        if (!_settings.ExperimentalAutoTriage)
        {
            return;
        }

        foreach (var run in _agents.EnqueueSettled())
        {
            _log.Write(
                LogLevel.Info,
                $"conversation over {run.SubjectId} settled and queued as run {run.Id}");
        }
    }

    private void Enqueue(Room room, IReadOnlyList<CachedMessage> arrived)
    {
        // SPEC §3, §9: the whole of the watcher's own initiative hangs off one key. Off, the
        // client still reads, still remembers and still raises toasts — it just never decides
        // by itself to spend money. `retry_run` is unaffected: a person asking for a run is not
        // the watcher deciding to.
        if (!_settings.ExperimentalAutoTriage)
        {
            return;
        }

        // SPEC §9: a personal room is a dialogue, so its run waits for the exchange to end —
        // EnqueueSettled raises it once the room has been quiet. Nothing is dropped here; the
        // arrival path simply is not the one that queues a conversation. The toast above has
        // already gone up, which is the half that is right per message.
        if (room.Kind == RoomKind.Direct)
        {
            return;
        }

        foreach (var message in arrived)
        {
            // A thread is a conversation too, in a room of any kind, and following one makes
            // every reply personally addressed — so a reply waits for the thread to settle by
            // the same rule. What is left for the arrival path is a mention that stands on its
            // own: somebody wrote a message naming the user, outside any thread.
            if (message.Tmid is not null)
            {
                continue;
            }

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
    private Room? Accept(RoomInfo raw)
    {
        // SPEC §4: rooms.get gives a direct message neither name nor fname, so the pair is taken
        // from the subscription before anything is stored — a room written under its id once
        // would stay under its id until it happened to change again.
        var info = _names.Named(raw);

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
