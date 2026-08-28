using System.Text;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The long-lived collector of SPEC §1, started by a Scheduled Task at logon. Two ways in and no
/// more: no arguments is the loop of §9, and <c>set-room</c> is the single write operation of
/// §11 — there is no MCP surface here on purpose.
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

        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        // SPEC §2: the log is opened before anything can refuse. A watcher started by a
        // Scheduled Task at logon has no console anybody reads, so a refusal that only reached
        // stderr would be a watcher that is simply absent for the rest of the day.
        using var log = new FileLogSink(FileLogSink.PathUnder(root));

        try
        {
            var settings = WatcherHostSettings.Read(CachePaths.SettingsFile(root));

            // SPEC §1: the watcher owns the schema, so this is the process that creates the file
            // and stamps the version — and it does so before the first request, not lazily on
            // the first row it has to write.
            using var cache = WatcherStartup.OpenCache(root);

            // The route is the first word alone (SPEC §11): set-room is a human operation that
            // ends, the bare binary is the loop that does not.
            return args.Length > 0 && string.Equals(args[0], SetRoomCommand.Name, StringComparison.Ordinal)
                ? SetRoom(args, cache, log)
                : await CollectAsync(settings, cache, log, root);
        }
        catch (CacheUnavailableException unavailable)
        {
            // SPEC §3, §10: a missing key or a missing [agent] section is a stop with a readable
            // line, never a default nobody asked for.
            log.Write(LogLevel.Error, unavailable.Message);
            Console.Error.WriteLine(unavailable.Message);
            return 1;
        }
    }

    /// <summary>
    /// The one write operation of SPEC §11, and the exit code of the process is its exit code:
    /// a refusal that came back as zero would be a script that carried on marking up rooms it
    /// never marked up.
    /// </summary>
    private static int SetRoom(IReadOnlyList<string> args, SqliteCache cache, ILogSink log)
    {
        var result = new SetRoomCommand(cache.Rooms, log).Run(args);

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
    /// The loop of SPEC §9 assembled over the real server, the real cache and the real
    /// <c>[agent]</c> commands. One <see cref="FailurePolicy"/> and one <see cref="FileSync"/>
    /// for the tail and for the backwards walk both: "how many refusals in a row has this room
    /// had" and "is this file already on disk" must have a single answer (SPEC §5, §8).
    /// </summary>
    private static async Task<int> CollectAsync(
        WatcherHostSettings settings,
        SqliteCache cache,
        ILogSink log,
        string root)
    {
        var clock = new SystemClock();
        var delay = new SystemDelay();

        using var http = new HttpClient { BaseAddress = settings.Credentials.BaseUrl };
        var server = new RocketServerClient(http, settings.Credentials, log);

        var mentions = new MentionsMe(new MyTeams(server, clock, log), cache.Messages, settings.Credentials);
        var files = new FileSync(server, cache.Files, clock, root);
        var failures = new FailurePolicy(cache.Rooms, clock, delay, log);

        var tail = new TailSync(
            server, cache.Rooms, cache.Messages, clock, settings.Watcher, log, mentions, files);

        var backfill = new Backfiller(
            server, cache.Rooms, cache.Messages, failures, clock, settings.Watcher, log, mentions, files);

        // SPEC §10: the classifier and the executor are the commands out of settings.ini, started
        // as processes. This is the only place ProcessAgentRunner is put together — everything
        // below it is decidable without a process, and a test that had to start `claude -p` would
        // be testing the machine.
        var agents = new AgentPipeline(
            cache.Runs,
            cache.Rooms,
            cache.Messages,
            new ProcessAgentRunner(log),
            clock,
            settings.Agent,
            log,
            settings.Watcher);

        var tick = new WatcherTick(
            server, cache.Rooms, tail, backfill, failures, clock, settings.Watcher, log, agents);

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
            $"watcher started, poll_seconds={settings.Watcher.PollSeconds}");

        await new WatcherLoop(tick, agents, delay, settings.Watcher, log).RunAsync(stop.Token);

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
