namespace RocketAgent.Core;

/// <summary>The <c>[watcher]</c> section of <c>settings.ini</c> (SPEC §3).</summary>
public sealed record WatcherSettings
{
    public int PollSeconds { get; init; } = 60;

    /// <summary>Deduplication window on the read path, not a cache policy (SPEC §6).</summary>
    public int FreshnessSeconds { get; init; } = 3;

    /// <summary>
    /// History pages per tick in total — for all rooms at once, not per room (SPEC §3, §6).
    /// </summary>
    public int BackfillPages { get; init; } = 1;

    /// <summary>Stop border for <see cref="RoomDepth.Recent"/>, in messages (SPEC §3, §12.10).</summary>
    public int RecentDepth { get; init; } = 200;

    /// <summary>How often the DELETED chain runs (SPEC §6).</summary>
    public int DeletesMinutes { get; init; } = 60;

    /// <summary>
    /// Period of the digest run over one room, in hours (SPEC §3, §10). Inside it a room that
    /// already had a pass gets no second one — the whole point of the summary is one call per
    /// room per period instead of one per message.
    /// </summary>
    public int DigestHours { get; init; } = 24;

    /// <summary>
    /// Ceiling on how many messages one digest run is handed (SPEC §3, §10). Cutting to it is
    /// stated in the report outright: shortening a summary in silence is a lie about how much
    /// of the period it covers.
    /// </summary>
    public int DigestMax { get; init; } = 300;

    /// <summary>Ceiling on one whole answer of the client, in characters (SPEC §3, §11).</summary>
    public int OutputMaxChars { get; init; } = 20_000;

    /// <summary>Ceiling on the body of one message inside an answer (SPEC §3, §11).</summary>
    public int MessageMaxChars { get; init; } = 4_000;

    /// <summary>
    /// Teams whose mentions do not concern the user, by name (SPEC §3, §9). He is in six teams
    /// and is genuinely wanted in some of them only; without this, a mention of a team he
    /// belongs to but is never needed in raises a toast and an agent run exactly like one
    /// addressed to him.
    ///
    /// Names and not ids, because a human writes this line and a name is what he knows. The
    /// mark is still decided on <c>_id</c> — the name is resolved through <c>teams.list</c>
    /// first, and a name that resolves to nothing is reported rather than ignored: a renamed
    /// team would otherwise switch the entry off with no sign of it anywhere.
    /// </summary>
    public IReadOnlyList<string> IgnoredTeams { get; init; } = [];

    /// <summary>
    /// How old a message may be and still raise a toast and an agent run (SPEC §9, steps 5 and 7).
    ///
    /// Measured: of 53 runs, forty-nine started in one thirty-second window — the first tick
    /// after the watcher came up, classifying hours of backlog the человек had already read — and
    /// twenty-six were older than a day. Among them were thread roots 36 and 63 days old, pulled
    /// back by a reaction, on their first arrival in the cache. Age is what tells all of those
    /// from a message worth interrupting somebody for.
    ///
    /// A window and not a rule about inserts: those old roots <b>were</b> inserts. Sixty minutes
    /// would have left five of the fifty-three standing.
    ///
    /// It decides what to wake somebody about, never what to remember: a stale message is still
    /// written to the cache with its mark (SPEC §6).
    /// </summary>
    public int NotifyMaxAgeMinutes { get; init; } = 60;

    /// <summary>
    /// <c>notify_kinds</c> — which toasts are raised at all (SPEC §2, §3; docs/bugs/26). A kind
    /// outside the list is dropped in <see cref="NotificationQueue.Post"/>, before anything is
    /// queued or shown.
    ///
    /// A toast is the one thing this client does outward without being asked — everything else
    /// it reads and writes into the cache — so it is the part that has to have a switch. The
    /// kinds are the axis because they are already the difference a person cares about: a
    /// message somebody wrote against the report of a run that finished.
    ///
    /// Not <see cref="NotifyMaxAgeMinutes"/>, which looks like it would do: that one is also the
    /// upper bound on queueing a conversation for an agent (docs/bugs/18), so silencing toasts
    /// with it would stop the runs whose reports are the toasts being kept.
    ///
    /// The three agent kinds by default, and <see cref="NotificationKind.Message"/> deliberately
    /// not among them — the user's decision, and the reason is that something else already does
    /// that job: «что мне написал в чате я вижу из уведомлений от официального клиента»
    /// (docs/bugs/26, docs/bugs/04). Two notifications about one message is one notification too
    /// many, and the one worth keeping is the one nothing else raises.
    ///
    /// This does switch a toast off for a file written before the key existed, which is the
    /// shape docs/bugs/15 warns about. It is accepted here with eyes open: the key is in the
    /// shipped template with the word to put back, so what changed is written down where a
    /// person looks, rather than living only in this property.
    /// </summary>
    public IReadOnlyList<NotificationKind> NotifyKinds { get; init; } =
    [
        NotificationKind.AgentDone,
        NotificationKind.AgentNoticed,
        NotificationKind.AgentWaitingUser,
        NotificationKind.AgentFailed,
    ];

    /// <summary>
    /// <c>queue_max_age_hours</c> — how long a run may stand in the queue before it is closed
    /// instead of carried out (SPEC §3, §10).
    ///
    /// Measured: forty <c>pending</c> rows on the live cache, all of them queued on 5 September
    /// inside eight seconds — the last tick before the watcher stopped — and still standing on
    /// 10 September. Starting the watcher would have carried out forty runs over five-day-old
    /// «спасибо» at ~$0.16 apiece.
    ///
    /// Its own key and not <see cref="NotifyMaxAgeMinutes"/>, though the two look alike. That
    /// one measures a message: is this recent enough to interrupt a human about. This one
    /// measures the wait of a row in a queue carried out one run at a time, and that scales with
    /// how long a run takes — 15–28 seconds normally and up to <c>timeout_minutes</c> (30) when
    /// one hangs. Sixty minutes of queue would therefore be spent by two hung runs, and
    /// everything behind them would be thrown away as stale while the watcher was up and working.
    ///
    /// Six hours: an order above the worst honest drain, two orders below the five days that
    /// prompted this.
    /// </summary>
    public int QueueMaxAgeHours { get; init; } = 6;

    /// <summary>
    /// <c>silence_minutes</c> — how long a personal room has to stay quiet before what
    /// accumulated in it is classified (SPEC §3, §9).
    ///
    /// A live exchange of twenty replies used to be twenty runs of <c>claude -p</c>: SPEC §9
    /// counts every message of a <c>d</c> room as addressed to the user, which is right for the
    /// toast and does not follow for a run. Measured at ~$0.16 and ~15 seconds a run, and by the
    /// time one finished the conversation had moved three messages on, so its answer was stale
    /// before it was shown.
    ///
    /// Silence and not a debounce by the clock: a personal chat is a dialogue, and a request cut
    /// in half is a request nothing can be decided about. The cost of that choice is accepted —
    /// somebody who writes without pausing gets no run until they stop.
    /// </summary>
    public int SilenceMinutes { get; init; } = 10;

    /// <summary>
    /// <c>experimental_auto_triage</c> — whether the watcher classifies chats on its own
    /// initiative at all (SPEC §3, §9, §10).
    ///
    /// This is the one switch over everything that spends money with nobody watching. Toasts are
    /// not behind it: they cost nothing and they are what a person expects of a messenger. Nor is
    /// <c>retry_run</c> — a human asking for a run is not the watcher deciding to.
    ///
    /// The default follows the build, which is what the user asked for: a Debug binary is the one
    /// being worked on, a Release binary is the one installed and left running. The key is
    /// written into <c>settings.ini</c> by <c>install</c>, so the difference is only ever visible
    /// in a file assembled by hand.
    /// </summary>
    /// <summary>
    /// <c>reader_max_pages</c> — how many pages of history one reader operation may fetch when
    /// the range asked for reaches further back than the cache goes (SPEC §6, §11).
    ///
    /// Not <c>backfill_pages</c>, and the difference is who waits. The watcher's budget is per
    /// tick, spent in the background, and deliberately below human pace — nobody is waiting for
    /// it. Here a person asked a question and is holding still until it is answered, so the same
    /// number would be absurd; but «столько, сколько понадобится» is a hundred requests over one
    /// remark in a chat.
    ///
    /// Five is an estimate anchored on a measurement, not a measurement. The official client
    /// asks for 50 messages per scroll (<c>method.call/loadHistory</c>); ours asks for 200 at a
    /// time, which is gentler — one request instead of four. So five pages is a thousand
    /// messages, about twenty scroll gestures of the real client, which is generous next to what
    /// anybody pages through by hand.
    /// </summary>
    public int ReaderMaxPages { get; init; } = 5;

    public bool ExperimentalAutoTriage { get; init; } =
#if DEBUG
        true;
#else
        false;
#endif
}
