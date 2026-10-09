using System.Globalization;

namespace RocketAgent.Core;

/// <summary>
/// Classification and the two agent steps of SPEC §10, plus step 7 of the watcher loop that
/// feeds them (SPEC §9).
///
/// Two steps and not one, because the split is the permission control: the classifier only names
/// a category, and the executor — the only half that does anything outward — runs only for the
/// modes that allow it.
/// </summary>
public sealed class AgentPipeline : IAgentQueue
{
    private readonly IRunStore _runs;
    private readonly IRoomStore _rooms;
    private readonly IMessageStore _messages;
    private readonly IAgentRunner _runner;
    private readonly IClock _clock;
    private readonly AgentSettings _settings;
    private readonly ILogSink _log;
    private readonly WatcherSettings _watcher;

    /// <summary>
    /// The toast of SPEC §10 — every finished run raises one except a <c>digest</c>. Optional
    /// here and required at the composition root, exactly as in <see cref="WatcherTick"/>.
    /// </summary>
    private readonly INotifier? _notifier;

    public AgentPipeline(
        IRunStore runs,
        IRoomStore rooms,
        IMessageStore messages,
        IAgentRunner runner,
        IClock clock,
        AgentSettings settings,
        ILogSink log)
        : this(runs, rooms, messages, runner, clock, settings, log, new WatcherSettings())
    {
    }

    /// <summary>
    /// The same pipeline with the <c>[watcher]</c> numbers the summary of SPEC §10 hangs on —
    /// <c>digest_hours</c> and <c>digest_max</c>. Additive on purpose: the personal run of SPEC
    /// §9 needs neither, and a caller that only queues messages should not have to hand over a
    /// period it never consults.
    /// </summary>
    public AgentPipeline(
        IRunStore runs,
        IRoomStore rooms,
        IMessageStore messages,
        IAgentRunner runner,
        IClock clock,
        AgentSettings settings,
        ILogSink log,
        WatcherSettings watcher,
        INotifier? notifier = null)
    {
        _notifier = notifier;
        _runs = runs;
        _rooms = rooms;
        _messages = messages;
        _runner = runner;
        _clock = clock;
        _settings = settings;
        _log = log;
        _watcher = watcher;
    }

    /// <summary>
    /// Step 7 of SPEC §9: only a message whose mark is <see cref="MentionsMeState.Personal"/>
    /// goes into the classification queue, and it enters as <see cref="RunStatus.Pending"/>.
    /// Everything else returns <c>null</c> and no row — <see cref="MentionsMeState.Everyone"/>
    /// belongs to the room's digest run (SPEC §10) and raising an agent per announcement per
    /// channel is exactly the noise the three states exist to avoid.
    ///
    /// The row is written before anything is known about the message, and <c>category</c> is
    /// <c>NOT NULL</c> (SPEC §4), so a queued run carries <see cref="AgentCategory.Unclassified"/>
    /// with no mode until the classifier names something else. SPEC §10 does not spell this out;
    /// the alternative — an empty string — would be a second way of saying "no category" in a
    /// column that already has one.
    /// </summary>
    public AgentRun? Enqueue(CachedMessage message)
    {
        if (message.MentionsMe != MentionsMeState.Personal)
        {
            return null;
        }

        return Queue(message);
    }

    /// <summary>
    /// The other half of step 7 for personal rooms (SPEC §9): one run per <b>conversation</b>,
    /// raised once the room has been quiet for <c>silence_minutes</c>.
    ///
    /// Measured: a live exchange of twenty replies was twenty runs of <c>claude -p</c>, because
    /// §9 counts every message of a <c>d</c> room as addressed to the user. That is right for the
    /// toast and follows for nothing else — at ~$0.16 and ~15 seconds a run, the conversation had
    /// moved three messages on by the time one finished, so its answer was stale before it was
    /// shown.
    ///
    /// Walked over the room store and not over what <c>rooms.get</c> returned this tick, for the
    /// same reason <see cref="RunDigestsAsync"/> is: silence means nothing arrived, so the room
    /// this is about is precisely the one the delta does not mention.
    ///
    /// The subject is the last message of the exchange, which is what makes this need no
    /// bookkeeping of its own: <see cref="Queue"/> already refuses a second run over the same
    /// message, so a room where nothing was said since the last run queues nothing.
    ///
    /// The two halves of step 7 are offered separately rather than one vetoing the other, and
    /// choosing between them is the tick's: which of them applies is a question about <b>when</b>
    /// a conversation is over, and the clock and the schedule are the tick's (SPEC §9).
    /// </summary>
    public IReadOnlyList<AgentRun> EnqueueSettled()
    {
        var settled = _clock.UtcNow.AddMinutes(-_watcher.SilenceMinutes);

        // The other end of the window, and it is not optional (docs/bugs/18). "Settled" on its
        // own is true of every conversation that ever happened — a thread that went quiet in
        // January is quiet by any measure. On the first live tick that queued 139 runs, 103 of
        // them over messages older than August.
        //
        // The bound is the one the arrival path already uses: too old to interrupt somebody
        // about is too old to pay for (SPEC §3, §9). So a conversation is queued for exactly the
        // span between "quiet long enough to be over" and "recent enough to matter".
        var fresh = _clock.UtcNow.AddMinutes(-_watcher.NotifyMaxAgeMinutes);
        var queued = new List<AgentRun>();

        // A thread is a conversation of its own, in a room of any kind, and it is the more
        // expensive of the two: measured on the live cache, 48 of 94 runs were raised by replies
        // inside threads, 38 of them in threads the user follows. One discussion produced
        // fourteen runs and another ten, and twelve of those messages were under twenty
        // characters — «спасибо», «уже вижу». Following a thread makes every reply in it
        // personally addressed (SPEC §12.20), which is right, and per-reply runs never followed
        // from it.
        //
        // The row the store hands back is the thread's newest message, so its ts is when the
        // thread last moved; nothing else has to be asked.
        foreach (var reply in _messages.LatestPersonalThreadReplies()
            .Where(message => message.Ts <= settled && message.Ts >= fresh))
        {
            Take(reply, queued);
        }

        foreach (var room in _rooms.All().Where(room => room.Kind == RoomKind.Direct))
        {
            var plain = Plain(room.Id);

            // Still being written in — the exchange is not over, and half a request is a request
            // there is nothing to decide about. Or long over: an archived personal chat is quiet
            // by every measure, and it is not news.
            if (plain.Count == 0 || plain[^1].Ts > settled || plain[^1].Ts < fresh)
            {
                continue;
            }

            if (plain.LastOrDefault(message => message.MentionsMe == MentionsMeState.Personal)
                is { } latest)
            {
                Take(latest, queued);
            }
        }

        return queued;
    }

    /// <summary>
    /// The room's messages that belong to no thread, oldest first — the room-level conversation
    /// (SPEC §9).
    ///
    /// A thread reply is out for the obvious reason, and <b>a thread root is out too</b>: it is
    /// the message its thread is about, so it belongs to that discussion and not to the one
    /// around it. Without that, a thread inside a personal chat was queued twice — once by the
    /// thread gate over the last reply, once by the room gate over the root, which is two runs
    /// over one exchange and exactly what this is all for. Roothood is read off the tmids present
    /// in the room, so it costs no second query.
    /// </summary>
    private List<CachedMessage> Plain(string roomId)
    {
        var all = _messages.ForRoom(roomId);
        var threads = all
            .Select(message => message.Tmid)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        return all
            .Where(message => message.Tmid is null && !threads.Contains(message.Id))
            .ToList();
    }

    /// <summary>
    /// Queues one settled conversation, unless its last message already has a run. Both gates
    /// reach it, so what "already covered" means is decided once.
    /// </summary>
    private void Take(CachedMessage subject, List<AgentRun> queued)
    {
        if (!Ran(subject.Id) && Queue(subject) is { } run)
        {
            queued.Add(run);
        }
    }

    /// <summary>
    /// What was said before <paramref name="subject"/> in the same exchange, oldest first
    /// (SPEC §9, §10).
    ///
    /// The exchange is delimited by the same silence that raised the run: walking back from the
    /// subject while each step is no further than <c>silence_minutes</c> from the one after
    /// it. So the batch is exactly what the gate decided was over, no new setting is involved,
    /// and the two cannot disagree about where a conversation ends.
    ///
    /// Cut from the old end by <c>digest_max</c>, like every other batch of §10: a room somebody
    /// writes in all day with no ten-minute gap is one conversation by this rule, and unbounded
    /// is not a size a prompt can be.
    /// </summary>
    private IReadOnlyList<CachedMessage> Conversation(Room room, CachedMessage subject)
    {
        // A thread carries its own boundary, which is what makes this the easier of the two: the
        // conversation is the thread, root included — the root is what the replies are about, and
        // without it a batch of «можешь глянуть?» explains nothing. No gap walk is needed, and
        // the silence above only decided that the discussion was over.
        if (subject.Tmid is { } tmid)
        {
            var root = _messages.Find(tmid);
            var replies = _messages.ForThread(tmid)
                .Where(message => message.Ts < subject.Ts)

                // The root is kept out of the cut rather than counted into it: dropping the one
                // message the whole thread is about would be the worst row to lose.
                .TakeLast(root is null ? _watcher.DigestMax : _watcher.DigestMax - 1);

            return (root is null ? replies : replies.Prepend(root)).ToList();
        }

        if (room.Kind != RoomKind.Direct)
        {
            return [];
        }

        var gap = TimeSpan.FromMinutes(_watcher.SilenceMinutes);

        // The same split the gate makes, and by the same helper: what belongs to a thread is that
        // thread's conversation, not this one.
        var before = Plain(room.Id).Where(message => message.Ts < subject.Ts).ToList();

        var taken = new List<CachedMessage>();
        var next = subject.Ts;

        for (var i = before.Count - 1; i >= 0 && next - before[i].Ts <= gap; i--)
        {
            taken.Add(before[i]);
            next = before[i].Ts;
        }

        taken.Reverse();
        return taken.TakeLast(_watcher.DigestMax).ToList();
    }

    /// <summary>
    /// Whether this message has a run already. Asked before queueing a settled conversation, so
    /// that a quiet room does not report the same run as newly queued on every tick — the tick
    /// writes a log line per run it raised, and a room nobody has written in since would fill the
    /// log with one a minute.
    /// </summary>
    private bool Ran(string subjectId) =>
        _runs.All().Any(run => string.Equals(run.SubjectId, subjectId, StringComparison.Ordinal));

    /// <summary>
    /// The insert itself, shared by both halves of step 7 so that the dedup rule and the shape of
    /// a queued row are written once.
    /// </summary>
    private AgentRun? Queue(CachedMessage message)
    {
        // SPEC §10: one run per message. Queueing the same _id again hands back the run that is
        // already there — otherwise a restart of the watcher over an unfinished queue would
        // double the work and the reports. Asked of the whole table rather than of an index of
        // its own: SPEC §4 allows no column that is not needed right now, and the queue of one
        // person is not a volume a scan can be felt on.
        var existing = _runs.All()
            .FirstOrDefault(run => string.Equals(run.SubjectId, message.Id, StringComparison.Ordinal));

        if (existing is not null)
        {
            return existing;
        }

        return _runs.Add(new AgentRun
        {
            Id = 0,
            SubjectId = message.Id,
            Category = AgentCategory.Unclassified,
            Mode = null,
            Status = RunStatus.Pending,

            // SPEC §4: queued now and not started — nobody has looked at the message yet, and
            // started_at stays NULL until RunAsync begins (docs/bugs/14).
            QueuedAt = _clock.UtcNow,
        });
    }

    /// <summary>
    /// Both steps of SPEC §10 over one queued run. The row turns
    /// <see cref="RunStatus.Running"/> when the classifier actually starts — the split from
    /// <see cref="RunStatus.Pending"/> exists so that after a crash it is visible what was
    /// queued and never looked at.
    ///
    /// Then, by the mode of the named category: <c>execute</c> and <c>ask</c> start the executor
    /// and end <see cref="RunStatus.Done"/> and <see cref="RunStatus.WaitingUser"/>;
    /// <c>notify</c> and <c>digest</c> start nothing and end <see cref="RunStatus.Done"/>; a name
    /// outside the list or an explicit <c>unclassified</c> ends
    /// <see cref="RunStatus.WaitingUser"/> with <c>category = 'unclassified'</c> and no mode. A
    /// failure of either step ends <see cref="RunStatus.Failed"/> with the error text in the
    /// report.
    ///
    /// Between the two steps stands <see cref="AgentSettings.AutoModes"/> (docs/bugs/22): a
    /// category whose mode the file does not allow gets classified and no further, and ends
    /// <see cref="RunStatus.WaitingUser"/> naming the mode that stopped it.
    /// </summary>
    public async Task<AgentRun> RunAsync(AgentRun queued, CancellationToken cancellationToken = default)
    {
        // SPEC §10: running is written before the call and not after it, because the whole point
        // of the two states is what a crash leaves behind — a row still saying pending must mean
        // nobody ever looked at the message.
        // SPEC §4, §14: and started_at is stamped in the same breath, because this is the moment
        // the column means. A summary sets it at its own insert — it never waits in a queue.
        var run = queued with { Status = RunStatus.Running, StartedAt = _clock.UtcNow };
        _runs.Save(run);

        var message = _messages.Find(queued.SubjectId);
        if (message is null)
        {
            return Finish(run, RunStatus.Failed, $"message '{queued.SubjectId}' is not in the cache");
        }

        var room = _rooms.Find(message.RoomId);
        if (room is null)
        {
            return Finish(run, RunStatus.Failed, $"room '{message.RoomId}' is not in the cache");
        }

        ClassifierVerdict verdict;
        try
        {
            verdict = await _runner.ClassifyAsync(
                new ClassifierRequest
                {
                    Command = _settings.Classifier,
                    Message = message,
                    Room = room,

                    // SPEC §10: a reply without its root is one line out of a conversation the
                    // classifier cannot see. A root that is not cached stays null rather than
                    // being fetched — the queue does not go to the server (SPEC §6).
                    ThreadRoot = message.Tmid is null ? null : _messages.Find(message.Tmid),

                    // SPEC §9: a personal run covers the conversation the silence closed, not
                    // the one line it ended on. Empty for every other kind of room, where a
                    // mention is a message addressed to somebody and stands on its own.
                    Conversation = Conversation(room, message),
                    Categories = _settings.Categories,
                },
                cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            // SPEC §10: «Ошибка любого шага — status='failed', текст ошибки в report, тост.»
            return Announce(room, Failed(run, "classifier", failure));
        }

        // SPEC §10: a name outside settings.ini and the word `unclassified` are one case —
        // neither names a category we have, so neither can be acted on. The list itself is left
        // exactly as the file wrote it: a new category is added by the user, after an explicit
        // question, and a client that invented them as it went would grow a policy nobody
        // approved — `execute` among the modes it could hand itself.
        var category = string.Equals(verdict.Category, AgentCategory.Unclassified, StringComparison.Ordinal)
            ? null
            : _settings.Categories.FirstOrDefault(known =>
                string.Equals(known.Name, verdict.Category, StringComparison.Ordinal));

        if (category is null)
        {
            _log.Write(
                LogLevel.Info,
                $"run {run.Id} on message {message.Id}: classifier named '{verdict.Category}', "
                + "which is not a category of settings.ini — waiting for the user");

            // SPEC §4: mode stays NULL. Filling it with anything, notify included, would claim a
            // decision that was never made.
            return Announce(
                room,
                Finish(
                    run with { Category = AgentCategory.Unclassified, Mode = null },
                    RunStatus.WaitingUser,
                    verdict.Reason));
        }

        run = run with { Category = category.Name, Mode = CategoryModes.ToRaw(category.Mode) };

        // docs/bugs/22: the gate stands here and not earlier, because the classifier is the half
        // that is safe to run always — it reads and names. What it named is on the row either
        // way, so a stopped run is one a person can read and judge: this is what the agent would
        // have done, and here is what it was going to do it in. That is what «turning the
        // categories on gradually» is — first you watch the verdicts, then you allow.
        if (!_settings.AutoModes.Contains(category.Mode))
        {
            var mode = CategoryModes.ToRaw(category.Mode);

            _log.Write(
                LogLevel.Info,
                $"run {run.Id} on message {message.Id}: category '{category.Name}' is "
                + $"'{mode}', which is not in [agent] auto_modes — nothing was started");

            // waiting_user and not done: the work was neither carried out nor broken, and
            // somebody has to decide which. It is the same landing an unrecognised category
            // gets, for the same reason — the run is waiting on a person, not on a machine.
            return Announce(
                room,
                Finish(
                    run,
                    RunStatus.WaitingUser,
                    // The classifier's own words first, the rule after (docs/bugs/22, amended).
                    // A toast shows about three lines, and with the rule in front all three went
                    // to boilerplate identical on every run, while the one sentence saying what
                    // the message was about got cut. The report is read in two places and the
                    // narrow one decides the order.
                    $"{verdict.Reason}\n\n"
                    + $"Категория '{category.Name}', режим '{mode}' не разрешён в "
                    + "[agent] auto_modes — ничего не запускалось."));
        }

        if (category.Mode is CategoryMode.Notify or CategoryMode.Digest)
        {
            // SPEC §10: no executor at all, and the run still closes as done rather than hanging
            // because nothing was started. The classifier's own explanation is what goes into the
            // report — SPEC §11 makes list_runs(category='digest') the digest itself, so an empty
            // report here would be an empty digest.
            return Announce(room, Finish(run, RunStatus.Done, verdict.Reason));
        }

        string report;
        try
        {
            report = await _runner.ExecuteAsync(
                new ExecutorRequest
                {
                    Command = _settings.ExecutorFor(category),
                    Message = message,
                    Category = category,
                    Conversation = Conversation(room, message),
                },
                cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            return Announce(room, Failed(run, "executor", failure));
        }

        // SPEC §10: `execute` finishes the job and ends done; `ask` gathered context and said
        // what is wanted from the human, so it ends waiting for him.
        return Announce(
            room,
            Finish(
                run,
                category.Mode == CategoryMode.Execute ? RunStatus.Done : RunStatus.WaitingUser,
                report));
    }

    /// <summary>
    /// The toast of SPEC §10 on a finished personal run. Every mode of the table raises one
    /// except <c>digest</c>, and so does a failure of either step and an unrecognised category —
    /// both end waiting for a human, and a run waiting for a human that never told him is a run
    /// that waits forever.
    ///
    /// A <c>digest</c> category is the one line the table leaves out: a summary is read when the
    /// human comes for it, through <c>list_runs(category='digest')</c> (SPEC §11), and a toast
    /// apiece would put back the noise the second axis of SPEC §4 exists to keep out. The
    /// summary run of <see cref="DigestAsync"/> raises none at all, whatever category comes
    /// back, for the same reason.
    /// </summary>
    private AgentRun Announce(Room room, AgentRun finished)
    {
        if (_notifier is not null
            && !string.Equals(finished.Mode, CategoryModes.ToRaw(CategoryMode.Digest), StringComparison.Ordinal))
        {
            // SPEC §2: posted and not shown — the system tool is reached by the host beside the
            // loop, so a slow toast cannot hold up the run behind this one.
            _notifier.Post(Notification.About(room, finished.Report, KindOf(finished)));
        }

        return finished;
    }

    /// <summary>
    /// The ending of a run as the toast titles it (SPEC §2). Three endings and three titles: a
    /// run waiting for the human is a request and not a report, and a failure wearing the title
    /// of a finished run is a message he stops looking at.
    ///
    /// The two statuses a run is never announced in — <see cref="RunStatus.Pending"/> and
    /// <see cref="RunStatus.Running"/> — are a refusal rather than a fifth title. Announcing
    /// one would mean a run was reported finished while it was still going.
    /// </summary>
    /// <summary>
    /// Which toast a finished run raises. By the status, and for a finished one also by the mode
    /// — because <c>done</c> covers two different things (docs/bugs/30): <c>execute</c> did the
    /// work, and <c>notify</c> started no executor at all. «Агент выполнил» over the second is a
    /// title claiming work that never happened.
    /// </summary>
    private static NotificationKind KindOf(AgentRun run) => run.Status switch
    {
        RunStatus.Done when string.Equals(
            run.Mode,
            CategoryModes.ToRaw(CategoryMode.Notify),
            StringComparison.Ordinal) => NotificationKind.AgentNoticed,
        RunStatus.Done => NotificationKind.AgentDone,
        RunStatus.WaitingUser => NotificationKind.AgentWaitingUser,
        RunStatus.Failed => NotificationKind.AgentFailed,
        _ => throw new ArgumentOutOfRangeException(
            nameof(run),
            run.Status,
            "an unfinished run raises no toast"),
    };

    /// <summary>
    /// Closes runs left <see cref="RunStatus.Running"/> by a process that died (SPEC §10).
    ///
    /// Called at start, before the queue is touched. Found live: run 54 sat at <c>running</c>
    /// for four days after the watcher went away, and §10 has no ending that means "still going
    /// since last week" — so the row was invisible to every later question and had to be cleared
    /// by hand against the database.
    ///
    /// Closed and not resumed. A run whose process died mid-flight is not worth continuing: what
    /// it had done is unknown, and re-running it would spend money on a guess. What is worth
    /// keeping is the reason, written into the report where every other ending writes one.
    ///
    /// <see cref="RunStatus.Pending"/> is deliberately untouched — it means "nobody has looked at
    /// this yet", which is exactly true after a crash and is what the queue resumes from.
    /// </summary>
    public Task RecoverAsync(CancellationToken cancellationToken = default)
    {
        foreach (var abandoned in _runs.All().Where(run => run.Status == RunStatus.Running).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();

            _runs.Save(abandoned with
            {
                Status = RunStatus.Failed,
                FinishedAt = _clock.UtcNow,
                Report = "прогон остался в running: процесс завершился, не дойдя до конца. "
                    + "Не возобновлён — что успело произойти, неизвестно.",
            });

            // SPEC §2: said out loud, because a watcher that tidied up after a crash in silence
            // would hide the crash, and the crash is the part worth knowing about.
            _log.Write(
                LogLevel.Warning,
                $"run {abandoned.Id} was left running by a process that died — closed as failed");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Every run still sitting in the queue, one after another. Deliberately not part of
    /// <see cref="Enqueue"/> and not part of the watcher tick: SPEC §9 asks the tick for the
    /// queueing alone, and a tick that also carried the runs out would tie the poll interval to
    /// however long an agent takes.
    ///
    /// A row older than <c>queue_max_age_hours</c> is closed here instead of carried out (SPEC
    /// §10). The queue has no expiry of its own otherwise: while the watcher runs it is filled
    /// and emptied within the minute, but a stopped watcher turns it into a bill that the next
    /// start pays — forty rows queued in eight seconds on 5 September were still standing on the
    /// 10th, ~$0.16 of <c>claude -p</c> apiece.
    /// </summary>
    public async Task RunPendingAsync(CancellationToken cancellationToken = default)
    {
        // Taken once, before the first run, and deliberately not per row. The queue is carried
        // out one run at a time, so the tail of a batch is minutes — with a hung run, up to
        // timeout_minutes — older by the time it is reached than the head. A border moving with
        // the clock would let a slow drain declare its own tail outdated, which is the threshold
        // eating the work it exists to protect.
        var border = _clock.UtcNow.AddHours(-_watcher.QueueMaxAgeHours);

        // Materialised first: RunAsync writes to the same store the query reads.
        var queued = _runs.All().Where(run => run.Status == RunStatus.Pending).ToList();

        foreach (var run in queued)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (run.QueuedAt < border)
            {
                Outdated(run);
                continue;
            }

            // SPEC §2, §9: its own reason and not the tick's. The run outlives the tick that
            // queued it — that separation is the point of step 7 — so borrowing the tick's scope
            // would mark lines with a tick that finished minutes ago.
            using var reason = Trace.Begin($"run={run.Id}");

            var finished = await RunAsync(run, cancellationToken);

            // SPEC §2: a run that worked said nothing at all until now, so the log showed only
            // the ones that broke. Half a picture is worse than none here — the burst that
            // prompted the trace ids looked like silence followed by three failures.
            _log.Write(
                LogLevel.Info,
                $"run {finished.Id} over {finished.SubjectId} finished: "
                + $"{finished.Category}/{finished.Mode ?? "-"} "
                + $"{RunStatuses.ToRaw(finished.Status)}");
        }
    }

    /// <summary>
    /// A run that stood in the queue past <c>queue_max_age_hours</c> (SPEC §3, §10).
    ///
    /// <see cref="RunStatus.Failed"/> and no new status: SPEC §4 has five and wants neither more
    /// nor fewer, and of the five this is the only honest one — the run produced no result, and
    /// <see cref="RunStatus.Done"/> would claim work that never happened. What "outdated" means
    /// lives in the report, where the forty live rows were closed by hand.
    ///
    /// No toast, unlike every other failure of SPEC §10. A failure is announced because a human
    /// can act on it; a five-day-old «спасибо» that was never classified is not, and forty of
    /// them at once at logon is the noise SPEC §2 exists to keep out.
    /// </summary>
    private void Outdated(AgentRun run)
    {
        Finish(
            run,
            RunStatus.Failed,
            $"outdated: поставлен в очередь {RocketTime.ToIso(run.QueuedAt)}, "
                + "вотчер стоял — прогон не запускался");

        // SPEC §2: out loud, for the same reason the crash cleanup is — a queue thrown away in
        // silence looks exactly like a queue that was empty, and the reason it filled up (the
        // watcher was off for days) is the part worth knowing.
        _log.Write(
            LogLevel.Warning,
            $"run {run.Id} over {run.SubjectId} stood in the queue since "
            + $"{RocketTime.ToIso(run.QueuedAt)} — closed as outdated, not carried out");
    }

    /// <summary>
    /// The second reason a run exists (SPEC §10): once per <c>digest_hours</c>, one run over
    /// every room with <see cref="RoomAttention.Digest"/> that saw new messages in the period.
    ///
    /// One run per <b>room</b> and not per message — a single machine channel would otherwise
    /// cost tens of thousands of calls a day. <see cref="RoomAttention.Mentions"/> and
    /// <see cref="RoomAttention.Ignore"/> get no summary at all: there only what is addressed to
    /// the user matters, and "what went on in general" is not wanted even in a digest.
    ///
    /// The batch is cut to <c>digest_max</c>, and the cut is stated in the report together with
    /// how many the period actually held — shortening a summary in silence is a lie about its
    /// completeness.
    /// </summary>
    public async Task<IReadOnlyList<AgentRun>> RunDigestsAsync(
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var periodStart = now.AddHours(-_watcher.DigestHours);
        var finished = new List<AgentRun>();

        // Materialised before the first run is written, because the loop below writes into the
        // same store the check for an earlier pass reads.
        var already = _runs.All();

        foreach (var room in _rooms.All().Where(room => room.Attention == RoomAttention.Digest))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // SPEC §10: once per digest_hours per room. A watcher polling every minute walks
            // this loop every minute, and without the check each pass would be a fresh run over
            // the same period — the per-message arithmetic the summary exists to avoid.
            if (already.Any(run =>
                string.Equals(run.SubjectId, room.Id, StringComparison.Ordinal)
                && run.QueuedAt >= periodStart))
            {
                continue;
            }

            // SPEC §10: the summary is raised by new messages and not by the clock alone —
            // otherwise a quiet room would pay for a report saying nothing happened, once a
            // period, forever. Everyone-mentions are in the batch: SPEC §9 keeps them out of the
            // personal queue precisely so they land here instead (§10).
            var accumulated = _messages.ForRoom(room.Id)
                .Where(message => message.Ts >= periodStart)
                .ToList();

            if (accumulated.Count == 0)
            {
                continue;
            }

            // SPEC §10, §11: cut from the old end, like an overflowing answer of the client —
            // for "what went on" the recent end is the part being asked about.
            var batch = accumulated.TakeLast(_watcher.DigestMax).ToList();

            var run = _runs.Add(new AgentRun
            {
                Id = 0,

                // SPEC §10: a digest run names the room it covers where a personal one names its
                // message, and both live in subject_id (SPEC §4).
                SubjectId = room.Id,

                // Nothing is classified yet and category is NOT NULL (SPEC §4), so the row opens
                // as unclassified with no mode, exactly as a queued personal run does.
                Category = AgentCategory.Unclassified,
                Mode = null,

                // No pending here: the run is not queued and then picked up later, it starts in
                // this call, and pending would say a crash left it unlooked-at (SPEC §10).
                Status = RunStatus.Running,

                // Both moments are this instant, and that is not a formality: a summary is not
                // queued and picked up later, it runs here, so it waited for nothing (SPEC §10).
                QueuedAt = now,
                StartedAt = now,
            });

            finished.Add(await DigestAsync(run, room, batch, accumulated.Count, cancellationToken));
        }

        return finished;
    }

    /// <summary>
    /// Step 1 over one room's batch, and step 2 never (SPEC §10): the summary is a report of what
    /// happened, not an instruction, and acting on a heap of other people's messages at once is
    /// wrong even when one of them reads like a task. So whatever category comes back, the
    /// executor stays unstarted.
    /// </summary>
    private async Task<AgentRun> DigestAsync(
        AgentRun run,
        Room room,
        IReadOnlyList<CachedMessage> batch,
        int accumulated,
        CancellationToken cancellationToken)
    {
        ClassifierVerdict verdict;
        try
        {
            verdict = await _runner.ClassifyDigestAsync(
                new DigestRequest
                {
                    Command = _settings.Classifier,
                    Room = room,
                    Messages = batch,
                    AccumulatedMessages = accumulated,
                    Categories = _settings.Categories,
                },
                cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(run, "digest classifier", failure);
        }

        var report = Announced(verdict.Reason, batch.Count, accumulated);

        var category = string.Equals(verdict.Category, AgentCategory.Unclassified, StringComparison.Ordinal)
            ? null
            : _settings.Categories.FirstOrDefault(known =>
                string.Equals(known.Name, verdict.Category, StringComparison.Ordinal));

        if (category is null)
        {
            _log.Write(
                LogLevel.Info,
                $"digest run {run.Id} on room {room.Id}: classifier named '{verdict.Category}', "
                + "which is not a category of settings.ini — waiting for the user");

            // SPEC §4, §10: the same landing as an unrecognised category on a personal run —
            // mode stays NULL, because no decision was made to record.
            return Finish(
                run with { Category = AgentCategory.Unclassified, Mode = null },
                RunStatus.WaitingUser,
                report);
        }

        // The mode is the category's own, as settings.ini writes it (SPEC §3, §4). It says what
        // the category means and not what was carried out: SPEC §10 forbids the executor on a
        // digest run whichever mode that turns out to be.
        return Finish(
            run with { Category = category.Name, Mode = CategoryModes.ToRaw(category.Mode) },
            RunStatus.Done,
            report);
    }

    /// <summary>
    /// SPEC §10: a cut batch says so in the report — «молча укоротить сводку значит соврать о
    /// полноте», and the report is what a human reads through
    /// <c>list_runs(category='digest')</c> (SPEC §11). An uncut one announces nothing, or every
    /// summary would carry a line about a ceiling it never came near.
    /// </summary>
    private static string Announced(string reason, int shown, int accumulated) =>
        shown >= accumulated
            ? reason
            : $"{reason}\n\n# в сводку вошло {shown.ToString(CultureInfo.InvariantCulture)} сообщений "
                + $"из {accumulated.ToString(CultureInfo.InvariantCulture)} за период; "
                + "пачка обрезана по digest_max со старого края";

    /// <summary>
    /// SPEC §10: a failure of either step is <c>failed</c> with the error text in the report. The
    /// text is the load-bearing part — a failed run with an empty report is indistinguishable
    /// from every other way a message can go unanswered, and the row is the only place that
    /// difference survives.
    /// </summary>
    private AgentRun Failed(AgentRun run, string step, Exception failure)
    {
        _log.Write(LogLevel.Error, $"run {run.Id}: {step} failed — {failure.Message}");
        return Finish(run, RunStatus.Failed, failure.Message);
    }

    private AgentRun Finish(AgentRun run, RunStatus status, string? report)
    {
        var finished = run with
        {
            Status = status,
            Report = report,
            FinishedAt = _clock.UtcNow,
        };

        _runs.Save(finished);
        return finished;
    }
}
