namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// One assembled client: fake network, fixed clock, in-memory stores, collecting log.
/// Services are created once and cached, because the round-robin position of the
/// backwards walk lives inside <see cref="Backfiller"/> and has to survive between ticks.
/// </summary>
internal sealed class TestWorld
{
    public const string Token = "tkn_S3cr3t_9f2aQx";
    public const string MyUserId = "usr-me-77";

    public static readonly Uri BaseUrl = new("https://workzone.chat/");

    /// <summary>The instant every test starts at — SPEC §12.19's measured moment.</summary>
    public static readonly DateTimeOffset Now = new(2026, 8, 15, 16, 9, 24, 337, TimeSpan.Zero);

    /// <summary>
    /// The <c>[agent]</c> and <c>[category.*]</c> sections as SPEC §3 writes them — the four
    /// categories, one per mode, and the two commands.
    ///
    /// With one deliberate difference: <c>auto_modes</c> here allows all four, while the shipped
    /// file allows two (docs/bugs/22). These tests are about where each mode lands once it is
    /// carried out, and gating them here would test the gate seventeen times over and the
    /// landings not at all. The gate has its own tests, and the shipped default has its own too
    /// — in <see cref="AgentSettingsTests"/> and <see cref="SettingsTemplateTests"/>, which is
    /// where a change to it has to show up.
    /// </summary>
    public static readonly AgentSettings SpecAgent = new()
    {
        Classifier = "claude -p --output-format json",
        Executor = "claude -p",
        AutoModes = [CategoryMode.Execute, CategoryMode.Ask, CategoryMode.Notify, CategoryMode.Digest],
        Categories =
        [
            new AgentCategory
            {
                Name = "action",
                Description = "Нужно что-то сделать прямо сейчас, действие технически выполнимо автоматически",
                Mode = CategoryMode.Execute,
            },
            new AgentCategory
            {
                Name = "question",
                Description = "От меня нужен ответ, решение или ручное действие",
                Mode = CategoryMode.Ask,
            },
            new AgentCategory
            {
                Name = "notice",
                Description = "Мне надо просто знать, что это произошло; действий не требуется",
                Mode = CategoryMode.Notify,
            },
            new AgentCategory
            {
                Name = "digest",
                Description = "Чат, где я наблюдатель: статусы и новости, которые меня прямо не касаются",
                Mode = CategoryMode.Digest,
            },
        ],
    };

    private TailSync? _tail;
    private Backfiller? _backfill;
    private HistoryWalk? _walk;
    private WatcherTick? _watcher;
    private RoomReader? _reader;
    private RoomNames? _names;
    private ReadOperations? _operations;
    private FailurePolicy? _failures;
    private MyTeams? _teams;
    private MentionsMe? _mentions;
    private FileSync? _fileSync;
    private AvatarSync? _avatars;
    private AgentPipeline? _agents;

    public TestWorld(WatcherSettings? settings = null, AgentSettings? agent = null)
    {
        Settings = settings ?? new WatcherSettings();
        AgentSettings = agent ?? SpecAgent;
        Handler = new RecordingHandler(Fake.Reply);
        Http = new HttpClient(Handler) { BaseAddress = BaseUrl };
        Credentials = new ServerCredentials { BaseUrl = BaseUrl, UserId = MyUserId, Token = Token };
        Server = new RocketServerClient(Http, Credentials, Log);
    }

    public FakeServer Fake { get; } = new();

    public RecordingHandler Handler { get; }

    public HttpClient Http { get; }

    public ServerCredentials Credentials { get; }

    public RocketServerClient Server { get; }

    public FixedClock Clock { get; } = new(Now);

    public InMemoryRoomStore Rooms { get; } = new();

    public InMemoryMessageStore Messages { get; } = new();

    public CollectingLog Log { get; } = new();

    public WatcherSettings Settings { get; }

    public RecordingDelay Delay { get; } = new();

    /// <summary>
    /// Shared by the tick and the walk, because the consecutive-refusal run of a room is one
    /// run whichever of its requests failed (SPEC §5, §9).
    /// </summary>
    public FailurePolicy Failures =>
        _failures ??= new FailurePolicy(Rooms, Clock, Delay, Log);

    public InMemoryFileStore Files { get; } = new();

    /// <summary>
    /// Where <c>cache\files</c> would go. Nothing is created until an attachment is actually
    /// downloaded, so the ordinary test leaves no directory behind.
    /// </summary>
    public string DataRoot { get; } =
        Path.Combine(Path.GetTempPath(), "rocket-agent-tests", Guid.NewGuid().ToString("n"));

    /// <summary>
    /// SPEC §8: one instance for both writers, like <see cref="Mentions"/> — the rules of "when
    /// is a file already on disk" must have a single answer.
    /// </summary>
    public FileSync FileSync =>
        _fileSync ??= new FileSync(Server, Files, Clock, DataRoot);

    /// <summary>
    /// The pictures of SPEC §2. Cached like the services above: whether a face is already on
    /// disk is a fact the second toast has to see, so both must hold one instance.
    /// </summary>
    /// <summary>
    /// An <see cref="AvatarSync"/> over the fake network, for a test that needs the queue but is
    /// not about faces. Its own temporary root, so nothing it writes outlives the test.
    /// </summary>
    public static AvatarSync NoAvatars(CollectingLog log) =>
        new(
            new RocketServerClient(
                new HttpClient(new RecordingHandler(_ => FakeReply.NetworkFailure())) { BaseAddress = BaseUrl },
                new ServerCredentials { BaseUrl = BaseUrl, UserId = MyUserId, Token = Token },
                log),
            new FixedClock(Now),
            log,
            Path.Combine(Path.GetTempPath(), "rocket-agent-tests", Guid.NewGuid().ToString("n")));

    public AvatarSync Avatars => _avatars ??= new AvatarSync(Server, Clock, Log, DataRoot);

    public TailSync Tail =>
        _tail ??= new TailSync(Server, Rooms, Messages, Clock, Settings, Log, Mentions, FileSync);

    /// <summary>One page backwards — shared by the watcher's budget and the reader's (SPEC §6).</summary>
    public HistoryWalk Walk => _walk ??= new HistoryWalk(Server, Rooms, Log, Mentions, FileSync);

    public Backfiller Backfill =>
        _backfill ??= new Backfiller(Server, Rooms, Messages, Failures, Clock, Settings, Log, Walk);

    /// <summary>
    /// SPEC §9, step 7: the tick queues the tail's personal messages, so it is assembled around
    /// the same <see cref="AgentPipeline"/> the agent tests drive directly.
    /// </summary>
    public WatcherTick Watcher =>
        _watcher ??= new WatcherTick(
            Server, Rooms, Tail, Backfill, Failures, Clock, Settings, Log, Names, Agents, Notifications);

    /// <summary>
    /// SPEC §4, §5: the names of every room. Cached like the services above — the subscription
    /// watermark lives in the instance, so a test about the second tick has to hold the same one.
    /// </summary>
    public RoomNames Names => _names ??= new RoomNames(Server, Rooms);

    public RoomReader Reader =>
        _reader ??= new RoomReader(Rooms, Messages, Tail, Clock, Settings, Walk, Server, Names);

    /// <summary>
    /// The one core of SPEC §11 — the read operations both surfaces are built on. Cached like
    /// the services above, so a test about a second call in the same agent turn holds the same
    /// instance.
    /// </summary>
    public ReadOperations Operations =>
        _operations ??= new ReadOperations(
            Rooms, Messages, Reader, Server, files: null, runs: Runs, clock: Clock);

    /// <summary>
    /// Cached like the services above, and for the same reason: the hour since the last
    /// <c>teams.list</c> lives inside the instance, so a test about the second read has to hold
    /// the same one (SPEC §9).
    /// </summary>
    public MyTeams Teams => _teams ??= new MyTeams(Server, Clock);

    /// <summary>
    /// The <c>mentions_me</c> mark of SPEC §9, step 4. Shared by the tail and the backwards
    /// walk, because §9 requires the mark on every write path; one instance keeps
    /// <c>teams.list</c> at one request an hour (SPEC §5).
    /// </summary>
    public MentionsMe Mentions => _mentions ??= new MentionsMe(Teams, Messages, Credentials, Settings, Log);

    /// <summary>The <c>[agent]</c> and <c>[category.*]</c> sections this world runs on (SPEC §3).</summary>
    public AgentSettings AgentSettings { get; }

    public InMemoryRunStore Runs { get; } = new();

    /// <summary>The external command of <c>[agent]</c>, recorded instead of started (SPEC §10).</summary>
    public RecordingAgentRunner Agent { get; } = new();

    /// <summary>
    /// The classification queue and the two steps of SPEC §10. Cached like the services above:
    /// a run is queued by one call and carried out by the next, and both have to meet the same
    /// store.
    /// </summary>
    public AgentPipeline Agents =>
        _agents ??= new AgentPipeline(
            Runs, Rooms, Messages, Agent, Clock, AgentSettings, Log, Settings, Notifications);

    /// <summary>
    /// The toasts of SPEC §2, §9 and §10 — posted here instead of shown. Nothing in the suite
    /// reaches a screen or a system tool.
    /// </summary>
    public RecordingNotifier Notifications { get; } = new();

    /// <summary>Puts a room straight into the store, bypassing <c>rooms.get</c>.</summary>
    public Room AddRoom(
        string id,
        RoomKind kind = RoomKind.Channel,
        RoomDepth depth = RoomDepth.Unset,
        RoomAttention attention = RoomAttention.Mentions,
        DateTimeOffset? syncedFrom = null,
        long syncedUpdatesMs = 0,
        long syncedDeletesMs = 0,
        bool backfillDone = false,
        bool accessible = true,
        DateTimeOffset? checkedAt = null,
        DateTimeOffset? serverUpdatedAt = null,
        string? fname = null)
    {
        var room = new Room
        {
            Id = id,
            Kind = kind,
            Name = id,
            Fname = fname ?? id,
            Depth = depth,
            Attention = attention,
            SyncedFrom = syncedFrom,
            SyncedUpdatesMs = syncedUpdatesMs == 0 ? Now.AddDays(-1).ToUnixTimeMilliseconds() : syncedUpdatesMs,
            SyncedDeletesMs = syncedDeletesMs == 0 ? Now.AddDays(-1).ToUnixTimeMilliseconds() : syncedDeletesMs,
            BackfillDone = backfillDone,
            Accessible = accessible,
            CheckedAt = checkedAt,
            ServerUpdatedAt = serverUpdatedAt ?? Now.AddMinutes(-5),
        };

        Rooms.Save(room);
        return room;
    }

    /// <summary>
    /// One message as the real parser hands it over. It is taken off a delta page rather than
    /// built by hand, so its <c>Raw</c> is the exact JSON the server sent — and that is the only
    /// place <c>mentions[]</c> and <c>replies[]</c> exist, since SPEC §4 gives them no column.
    /// </summary>
    public async Task<ServerMessage> IncomingAsync(string messageJson)
    {
        Fake.Updated = ServerJson.SyncPage(updated: [messageJson]);

        var page = await Server.SyncMessagesAsync(
            "room-any",
            SyncChain.Updated,
            Now.AddDays(-1).ToUnixTimeMilliseconds(),
            RocketLimits.SyncPageCount);

        return page.Updated.Single();
    }

    /// <summary>The same message, already sitting in the cache — a thread root, for instance.</summary>
    public async Task<CachedMessage> CacheAsync(string messageJson)
    {
        var row = CachedMessage.From(await IncomingAsync(messageJson));
        Messages.Upsert(row);
        return row;
    }

    /// <summary>Every recorded request that hit one of the three history endpoints.</summary>
    public IReadOnlyList<RecordedRequest> HistoryRequests() =>
        Handler.Requests
            .Where(r => r.Path is RocketEndpoints.ChannelsHistory
                or RocketEndpoints.GroupsHistory
                or RocketEndpoints.ImHistory)
            .ToList();

    /// <summary>Every recorded request that went for a picture (SPEC §2, §5).</summary>
    public IReadOnlyList<RecordedRequest> AvatarRequests() =>
        Handler.Requests
            .Where(r => r.Path.StartsWith(RocketEndpoints.AvatarPrefix, StringComparison.Ordinal))
            .ToList();

    /// <summary>Every recorded request that went for an attachment (SPEC §8, §12.6).</summary>
    public IReadOnlyList<RecordedRequest> FileRequests() =>
        Handler.Requests
            .Where(r => r.Path.StartsWith(RocketEndpoints.FileUploadPrefix, StringComparison.Ordinal))
            .ToList();

    public IReadOnlyList<RecordedRequest> SyncRequests(string? type = null) =>
        Handler.Requests
            .Where(r => r.Path == RocketEndpoints.SyncMessages)
            .Where(r => type is null || r.Query("type") == type)
            .ToList();
}
