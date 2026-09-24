using System.Globalization;
using RocketAgent.Core;

namespace RocketAgent.Reader;

/// <summary>
/// The read-only client of SPEC §1: two surfaces over one core — <c>rocket-reader mcp</c>
/// speaks MCP over stdio, <c>rocket-reader &lt;команда&gt;</c> is the same operations as a CLI.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // SPEC §11: the answer is taken by the calling process as bytes, so the encoding is set
        // before a single character is written and not left to the console code page.
        Console.OutputEncoding = CliSurface.OutputEncoding;
        Console.InputEncoding = CliSurface.OutputEncoding;

        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        try
        {
            // SPEC §11.1: install and uninstall are answered before settings.ini is read and
            // before the database is opened. Neither needs a token or a row, and install is the
            // command a human runs first — refusing it because the watcher has not been started
            // yet would be back to front.
            if (Route(args) == ReaderRoute.Registration)
            {
                return Answer(
                    new McpRegistrationCommand(
                        McpHosts.For(HostSystem.Current, UserRoot(root), Home()),
                        Executable()).Run(args));
            }

            // SPEC §1: the watcher owns the schema. A missing file or a version we do not expect
            // is a stop with a readable line, never a database repaired underneath itself.
            using var cache = SqliteCache.OpenForReader(CachePaths.DatabaseFile(root));
            var settings = ReaderSettings.Read(CachePaths.SettingsFile(root));
            var operations = Core(cache, settings, root);

            if (Route(args) == ReaderRoute.Mcp)
            {
                // SPEC §11.1: the gated tools come from the command line and from nowhere else.
                // The room store travels with the flag, so a surface without it has no set_room
                // to offer even by mistake.
                var debug = args.Contains(McpStdioServer.DebugFlag, StringComparer.Ordinal);

                // To stderr, which the host writes to its own log — the only place a person can
                // see which binary the MCP server is actually running. Answering that took a
                // day once, because the registration pointed at a build two days older than the
                // fix being looked for.
                Console.Error.WriteLine($"rocket-reader {BuildVersion.Current} starting on stdio");

                await McpStdioServer.RunAsync(
                    new McpSurface(operations, settings.Watcher, cache.Rooms, debug));
                return 0;
            }

            return Answer(await new CliSurface(operations, settings.Watcher).RunAsync(args));
        }
        catch (CacheUnavailableException unavailable)
        {
            Console.Error.WriteLine(unavailable.Message);
            return 1;
        }
        catch (RocketRequestFailed refused)
        {
            // The last net: SPEC §11 wants a readable line and a non-zero code, and the surfaces
            // above cannot catch what happens while they are being assembled.
            Console.Error.WriteLine(refused.Message);
            return 1;
        }
    }

    /// <summary>
    /// Which surface the arguments ask for. The choice is the first word alone, so a command
    /// named after an operation can never be swallowed by the transport.
    /// </summary>
    public static ReaderRoute Route(IReadOnlyList<string> args) =>
        args.Count == 0
            ? ReaderRoute.Cli
            : args[0] switch
            {
                "mcp" => ReaderRoute.Mcp,

                // SPEC §11.1: the two registration verbs are decided here, before either surface
                // exists, which is what keeps them off the list an agent can call.
                McpRegistrationCommand.InstallName or McpRegistrationCommand.UninstallName =>
                    ReaderRoute.Registration,

                _ => ReaderRoute.Cli,
            };

    /// <summary>
    /// What a command of SPEC §11 answers with, and the exit code of the process is its exit
    /// code: a refusal that came back as zero would be a caller carrying on as though it had the
    /// answer, or a human believing his client now knows about the chat.
    /// </summary>
    private static int Answer(CliResult result)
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
    /// The folder the MCP clients keep their configuration under (SPEC §11.1): <c>%APPDATA%</c>
    /// on Windows, the home folder on the other two — the same meaning the watcher's autostart
    /// target gives "the user's own folder", so both self-installs compose from one idea of it.
    /// </summary>
    private static string UserRoot(string appDataRoot) =>
        HostSystem.Current == HostPlatform.Windows
            ? appDataRoot
            : Home();

    /// <summary>
    /// The home folder, which the console client composes its <c>~/.claude.json</c> from
    /// (docs/bugs/25). On Windows this is not <c>%APPDATA%</c>, which is why the host list takes
    /// both roots instead of deriving one from the other.
    /// </summary>
    private static string Home() =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// The binary that is running right now. SPEC §11.1 registers this path and never a guessed
    /// one: a client started against a path that only happens to be right today is a server that
    /// stops coming up the day the reader is moved.
    /// </summary>
    private static string Executable() =>
        Environment.ProcessPath
        ?? throw new CacheUnavailableException(
            "the path of the running reader is not known, so there is nothing to register");

    /// <summary>
    /// The one core of SPEC §11, assembled around the shared cache file. The reader holds a
    /// token (SPEC §1) because catching a room's tail up is part of reading it.
    /// </summary>
    private static ReadOperations Core(SqliteCache cache, ReaderSettings settings, string root)
    {
        var clock = new SystemClock();
        var log = new ConsoleLog();
        var http = new HttpClient { BaseAddress = settings.Credentials.BaseUrl };
        var server = new RocketServerClient(http, settings.Credentials, log);
        var mentions = new MentionsMe(
            new MyTeams(server, clock, log),
            cache.Messages,
            settings.Credentials,
            settings.Watcher,
            log);
        // SPEC §8: one FileSync for the writer and for get_file — the rules of "is this file
        // already on disk" must have a single answer.
        var files = new FileSync(server, cache.Files, clock, root);
        var tail = new TailSync(
            server, cache.Rooms, cache.Messages, clock, settings.Watcher, log, mentions, files);
        // SPEC §6, §11: the same walk the watcher uses, spent here on demand and bounded by
        // reader_max_pages — a question about last month has to be answerable (docs/bugs/13).
        var walk = new HistoryWalk(server, cache.Rooms, log, mentions, files);
        // SPEC §5: rooms.get plus subscriptions.get, so a room the watcher has never seen can
        // still be opened by the name a person knows it by (docs/bugs/13).
        var names = new RoomNames(server, cache.Rooms);
        var reader = new RoomReader(
            cache.Rooms, cache.Messages, tail, clock, settings.Watcher, walk, server, names);

        // SPEC §11, «объявленное обязано работать»: list_runs, get_run and retry_run are
        // registered on both surfaces, so the runs store has to be here — a core assembled
        // without it would refuse three of the nine operations in the live binary while the list
        // still promised them. The clock travels for the same reason: retry_run stamps
        // started_at on the row it queues.
        return new ReadOperations(cache.Rooms, cache.Messages, reader, server, files, cache.Runs, clock);
    }

    /// <summary>Real time, read in one place so nothing below reaches for <c>UtcNow</c>.</summary>
    private sealed class SystemClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// The reader's log is stderr: stdout carries the answer and the caller parses it, so a
    /// diagnostic line there would be read back as part of the transcript (SPEC §11).
    /// </summary>
    private sealed class ConsoleLog : ILogSink
    {
        public void Write(LogLevel level, string message) =>
            Console.Error.WriteLine($"{level.ToString().ToLowerInvariant()}: {Trace.Mark(message)}");
    }

}
