using System.Text;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The long-lived collector of SPEC §1, started by a Scheduled Task at logon. No arguments is
/// the loop of §9; <c>set-room</c> is the single write operation of §11, and <c>install</c> and
/// <c>uninstall</c> put the watcher into the system's service manager (§2). All three are human
/// commands — there is no MCP surface here on purpose.
/// </summary>
public static class Program
{
    /// <summary>
    /// SPEC §11: the answer is taken by the calling process as bytes, so the encoding is stated
    /// outright instead of being left to the console code page. No byte order mark — the caller
    /// reads the stream as data, and a preamble would be data too.
    /// </summary>
    private static readonly Encoding OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = OutputEncoding;

        // The first thing said, before the lock, the settings and the log — because until
        // something is printed, a watcher started by hand is indistinguishable from one that did
        // not start. Asked for by name after a start that showed nothing at all, which turned
        // out to be a self-contained build published weeks earlier and still sitting in
        // bin\…\win-x64.
        //
        // Which binary is running is the other half: rocket-reader has printed exactly this line
        // since the day answering that question cost a day, because the MCP registration pointed
        // at a build two days older than the fix being looked for.
        Console.Error.WriteLine($"rocket-watcher {BuildVersion.Current} starting");

        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        // docs/bugs/39: before the lock, because set-room has to work while the collector is
        // up. The lock below is held by every start of this binary (docs/bugs/23), and that was
        // decided when the only other commands were install and uninstall, which a person runs
        // once. Room markup is not once: it is the whole of `rocket-triage`, it happens
        // whenever a chat is created, and the collector running is the normal state — so the
        // rule as written meant «stop the watcher to tell it what to collect».
        //
        // Nothing is given up by letting it through. The lock exists so there is one collector,
        // and this is not one: it writes a row and exits. Two writers on the file are what WAL
        // and busy_timeout are for (SPEC §1), and the log stays exclusive — this command says
        // what it did on stderr, where the human who typed it is.
        if (args.Length > 0 && string.Equals(args[0], SetRoomCommand.Name, StringComparison.Ordinal))
        {
            return Answer(MarkUpRoom(args, root));
        }

        // docs/bugs/23: before the log, and before everything else. Held by every start of this
        // binary and not only by the collector, because the log is what the second process dies
        // on either way: FileLogSink opens watcher.log FileShare.Read, so a second writer — the
        // loop, set-room or install alike — cannot have it. Letting install through would mean
        // making the log shareable, and that was measured: two processes appending to one file
        // opened FileShare.ReadWrite kept 500 of 1000 lines, because .NET writes at a position
        // each process tracks for itself. A log that quietly loses half its lines is a worse
        // trade than «stop the watcher, then install».
        using var only = WatcherLock.TryAcquire(root);
        if (only is null)
        {
            // Straight to stderr: the log belongs to the copy that is already running, and this
            // process has no business appending to it.
            Console.Error.WriteLine(WatcherLock.AlreadyRunning);
            return 1;
        }

        // SPEC §2: the log is opened before anything can refuse. A watcher started by a
        // Scheduled Task at logon has no console anybody reads, so a refusal that only reached
        // stderr would be a watcher that is simply absent for the rest of the day.
        using var log = new FileLogSink(FileLogSink.PathUnder(root));

        // SPEC §2: this project builds twice, and only one of the two can show a toast. Started
        // from the other folder on Windows, the watcher works in every respect but the one a
        // person notices — it collects, it classifies, and it says nothing. The complaint then
        // is «уведомлений нет», which points at the rooms and the marking rather than at the
        // binary. Refused here instead, once, before anything is read or written.
        if (!WatcherPlatform.ToastsAvailable && HostSystem.Current == HostPlatform.Windows)
        {
            // Into the log as well as onto stderr: a Scheduled Task started this with no console
            // anybody reads, and a refusal only stderr saw is a watcher that is simply absent.
            const string refusal =
                "this is the framework-neutral build and it has no Windows toast in it — "
                + "run the one from bin\\<configuration>\\net10.0-windows10.0.19041.0 instead";

            log.Write(LogLevel.Error, refusal);

            return Answer(new WatcherCliResult { ExitCode = 1, Stderr = refusal });
        }

        try
        {
            // The route is the first word alone (SPEC §11): set-room, install and uninstall are
            // human operations that end, the bare binary is the loop that does not.
            //
            // install and uninstall are answered before settings.ini is read and before the
            // database is opened, because neither needs a token or a row: install is the command
            // a human runs first, and refusing it because the file it will later read is not
            // written yet would be back to front (SPEC §2).
            if (args.Length > 0
                && args[0] is AutostartCommand.InstallName or AutostartCommand.UninstallName)
            {
                return Answer(await new AutostartCommand(Autostart(log, root), log).RunAsync(args));
            }

            var settings = WatcherHostSettings.Read(CachePaths.SettingsFile(root));

            // SPEC §1: the watcher owns the schema, so this is the process that creates the file
            // and stamps the version — and it does so before the first request, not lazily on
            // the first row it has to write.
            using var cache = WatcherStartup.OpenCache(root);

            if (args.Length == 0)
            {
                // SPEC §2: the toast pictures come out of the binary once, here, before the
                // first tick — not on the way to a toast, where a refusal would arrive at
                // whatever hour the first mention did. A resource missing from the build is a
                // startup refusal like any other CacheUnavailableException.
                var pictures = await ToastPictures.EnsureAsync(root);

                return await CollectAsync(settings, cache, log, root, pictures);
            }

            // A word that is none of the three is refused rather than quietly taken for one of
            // them: a typo answered by the collector starting is a human who thinks he marked up
            // a room (SPEC §11). set-room is answered above, before the lock (docs/bugs/39), so
            // by here it can only be a word nobody knows.
            return Answer(new WatcherCliResult
            {
                ExitCode = 1,
                Stderr = $"unknown command '{args[0]}' — {SetRoomCommand.Name}, "
                    + $"{AutostartCommand.InstallName} or {AutostartCommand.UninstallName}",
            });
        }
        catch (CacheUnavailableException unavailable)
        {
            // SPEC §3, §10: a missing key or a missing [agent] section is a stop with a readable
            // line, never a default nobody asked for.
            log.Write(LogLevel.Error, unavailable.Message);
            Console.Error.WriteLine(unavailable.Message);
            return 1;
        }
        catch (Exception failure)
        {
            // docs/bugs/38: the last line of the log, whatever kills the process. Everything
            // above writes its refusals down; dying did not, and a watcher.log holding one
            // «started» line per attempt and nothing after it reads exactly like a quiet day.
            // Measured 23 October — nine days of that, and the only other evidence was the
            // Scheduled Task's 0xE0434352.
            //
            // The type is named as well as the message: «unknown status 'closed' in agent_runs»
            // says what happened, and which exception carried it says where to look.
            log.Write(
                LogLevel.Error,
                $"watcher stopped by an unhandled {failure.GetType().Name}: {failure.Message}");

            // The whole thing to stderr, where a console or a task's output can still take it:
            // the log line is for the human, the trace is for the next session.
            Console.Error.WriteLine(failure);
            return 1;
        }
    }

    /// <summary>
    /// <c>set-room</c>, run beside a collector that may well be up (docs/bugs/39).
    ///
    /// Opened the reader's way and not the watcher's: <see cref="SqliteCache.OpenForReader"/>
    /// writes rows but never creates or migrates, and SPEC §1 gives schema ownership to the
    /// collector alone. A cache that is not there, or one stamped by another build, comes back
    /// as the line that names the version rather than as a file this command made up.
    /// </summary>
    private static WatcherCliResult MarkUpRoom(string[] args, string root)
    {
        try
        {
            using var cache = SqliteCache.OpenForReader(CachePaths.DatabaseFile(root));

            return new SetRoomCommand(cache.Rooms, new ConsoleLogSink()).Run(args);
        }
        catch (CacheUnavailableException unavailable)
        {
            return new WatcherCliResult { ExitCode = 1, Stderr = unavailable.Message };
        }
    }

    /// <summary>
    /// What a human command of SPEC §11 answers with, and the exit code of the process is its
    /// exit code: a refusal that came back as zero would be a script that carried on believing
    /// it had marked up a room, or that the collector comes up at the next logon.
    /// </summary>
    private static int Answer(WatcherCliResult result)
    {
        if (result.Stdout.Length > 0)
        {
            Console.Out.WriteLine(result.Stdout);
        }

        if (result.Stderr.Length > 0)
        {
            Console.Error.WriteLine(result.Stderr);
        }

        return result.ExitCode;
    }

    /// <summary>
    /// The service manager of this system (SPEC §2), pointed at the binary that is running right
    /// now — <c>install</c> registers the executable the human just typed, not one guessed at.
    ///
    /// This is the only place <c>install</c> and <c>uninstall</c> can be reached from. An agent
    /// reading untrusted message text has no business registering or removing a service on the
    /// machine it runs on, so the two never leave the watcher's own command line (SPEC §11).
    /// </summary>
    private static IAutostart Autostart(ILogSink log, string root) =>
        WatcherPlatform.Autostart(
            HostSystem.Current,
            new AutostartTarget
            {
                ExecutablePath = Environment.ProcessPath
                    ?? throw new CacheUnavailableException(
                        "the path of the running watcher is not known, so there is nothing to register"),
                UserRoot = root,
            },
            new ProcessCommandLauncher(log),
            log);

    /// <summary>
    /// The loop of SPEC §9 assembled over the real server, the real cache and the real
    /// <c>[agent]</c> commands. One <see cref="FailurePolicy"/> and one <see cref="FileSync"/>
    /// for the tail and for the backwards walk both: "how many refusals in a row has this room
    /// had" and "is this file already on disk" must have a single answer (SPEC §5, §8).
    /// </summary>
    private static async Task<int> CollectAsync(
        WatcherHostSettings settings,
        SqliteCache cache,
        ILogSink log,
        string root,
        ToastPictures pictures)
    {
        var clock = new SystemClock();
        var delay = new SystemDelay();

        using var http = new HttpClient { BaseAddress = settings.Credentials.BaseUrl };
        var server = new RocketServerClient(http, settings.Credentials, log);

        var mentions = new MentionsMe(
            new MyTeams(server, clock, log),
            cache.Messages,
            settings.Credentials,
            settings.Watcher,
            log);
        var files = new FileSync(server, cache.Files, clock, root);
        var failures = new FailurePolicy(cache.Rooms, clock, delay, log);

        var tail = new TailSync(
            server, cache.Rooms, cache.Messages, clock, settings.Watcher, log, mentions, files);

        // SPEC §6: one walk for both binaries — the reader digs backwards on demand now
        // (docs/bugs/13), and where coverage begins must have one implementation.
        var walk = new HistoryWalk(server, cache.Rooms, log, mentions, files);

        var backfill = new Backfiller(
            server, cache.Rooms, cache.Messages, failures, clock, settings.Watcher, log, walk);

        // SPEC §10: the classifier and the executor are the commands out of settings.ini, started
        // as processes. This is the only place ProcessAgentRunner is put together — everything
        // below it is decidable without a process, and a test that had to start `claude -p` would
        // be testing the machine.
        // SPEC §2: the one place the running system is turned into a toast tool. Everything
        // below holds INotifier, so neither the tick nor the loop nor the queue knows which of
        // the three it got — and the queue is what makes the showing happen outside the tick.
        var toasts = new NotificationQueue(
            WatcherPlatform.ToastDisplay(HostSystem.Current, new ProcessCommandLauncher(log), pictures),
            log,
            new AvatarSync(server, clock, log, root),
            settings.Watcher.NotifyKinds);

        var agents = new AgentPipeline(
            cache.Runs,
            cache.Rooms,
            cache.Messages,
            new ProcessAgentRunner(
                log,
                TimeSpan.FromMinutes(settings.Agent.TimeoutMinutes),
                settings.Agent.WorkingDirectory),
            clock,
            settings.Agent,
            log,
            settings.Watcher,
            toasts);

        var tick = new WatcherTick(
            server,
            cache.Rooms,
            tail,
            backfill,
            failures,
            clock,
            settings.Watcher,
            log,
            new RoomNames(server, cache.Rooms),
            agents,
            toasts);

        using var stop = new CancellationTokenSource();

        // Ctrl+C ends the loop between ticks rather than killing the process inside one: a tick
        // abandoned halfway would leave watermarks ahead of the rows they describe (SPEC §6).
        Console.CancelKeyPress += (_, pressed) =>
        {
            pressed.Cancel = true;
            stop.Cancel();
        };

        log.Write(
            LogLevel.Info,
            $"watcher {BuildVersion.Current} started, poll_seconds={settings.Watcher.PollSeconds}");

        // SPEC §10 recovery happens inside the loop now and not here (docs/bugs/38): awaited
        // on this line it sat outside the loop's promise, and one unreadable row ended the
        // process between the «started» line and the first tick.
        await new WatcherLoop(tick, agents, delay, settings.Watcher, log, toasts).RunAsync(stop.Token);

        log.Write(LogLevel.Info, "watcher stopped");
        return 0;
    }

    /// <summary>Real time, read in one place so nothing below reaches for <c>UtcNow</c>.</summary>
    private sealed class SystemClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// The real pause — the cadence of SPEC §9 and the <c>Retry-After</c> wait of SPEC §5. Behind
    /// an interface so both are observable from a test without a test that sleeps.
    /// </summary>
    private sealed class SystemDelay : IDelay
    {
        public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default) =>
            Task.Delay(duration, cancellationToken);
    }
}
