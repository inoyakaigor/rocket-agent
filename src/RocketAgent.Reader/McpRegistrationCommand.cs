using System.Globalization;

namespace RocketAgent.Reader;

/// <summary>
/// <c>rocket-reader install</c> and <c>rocket-reader uninstall</c> (SPEC §11.1) — the reader
/// putting itself into the MCP configuration of every client on this machine, and taking itself
/// back out.
///
/// Human commands, the way the watcher's autostart pair is, and deliberately not on the MCP
/// surface: <c>install</c> decides what a desktop client will execute at its next start. An
/// agent reading untrusted message text must not reach the verb that answers that question —
/// which is why the route is settled in <see cref="Program.Route"/> before either surface is
/// built (SPEC §11.1).
/// </summary>
public sealed class McpRegistrationCommand
{
    public const string InstallName = "install";

    public const string UninstallName = "uninstall";

    /// <summary>
    /// What the registration is called in the client's list — and, before anything else, the
    /// prefix of every tool name the agent sees in its starting list: <c>mcp__rocket-chat__…</c>.
    ///
    /// It names the system and not our utility, which is docs/bugs/19: the tools are deferred,
    /// so until something searches for them their names are all the agent has, and
    /// <c>rocket-agent</c> reads as the name of a program rather than as the place the team's
    /// correspondence lives. Measured twice — two work sessions asked about «чат по задаче» and
    /// neither reached Rocket.Chat, the second without so much as a search.
    ///
    /// Renaming leaves the old entry behind in every config already written, so
    /// <see cref="LegacyNames"/> exists and <c>install</c> clears them.
    /// </summary>
    public const string ServerName = "rocket-chat";

    /// <summary>
    /// The development build's own name, so the two registrations sit side by side instead of
    /// overwriting each other. This is the operational half of SPEC §11.1: a release build stays
    /// in the client the human reads his chats through, while a development build is rebuilt in
    /// the middle of a session — one name for both would mean every rebuild broke the working
    /// one under his hands.
    /// </summary>
    public const string DebugServerName = "rocket-chat-debug";

    /// <summary>
    /// What the registrations were called before docs/bugs/19. An <c>install</c> removes them on
    /// its way in: left alone, the client would offer both sets of tools, the agent would see
    /// one operation twice under two names, and the stale entry would still point at whatever
    /// path the old command wrote.
    ///
    /// The pair is kept rather than erased from the code, because a config written by an older
    /// build outlives the build that wrote it.
    /// </summary>
    public static IReadOnlyList<string> LegacyNames { get; } = ["rocket-agent", "rocket-agent-debug"];

    /// <summary>SPEC §11: zero on success, non-zero on a refusal.</summary>
    private const int Success = 0;

    private const int Refused = 1;

    private readonly IReadOnlyList<McpHost> _hosts;
    private readonly string _executablePath;

    public McpRegistrationCommand(IReadOnlyList<McpHost> hosts, string executablePath)
    {
        _hosts = hosts;
        _executablePath = executablePath;
    }

    private static string Usage =>
        $"usage: rocket-reader {InstallName}|{UninstallName} [{McpStdioServer.DebugFlag}]";

    /// <summary>
    /// Applies one of the two verbs to every host and prints what happened at each. The report
    /// is the point of the command as much as the write is: a registration a human cannot see is
    /// one he cannot undo, and the file he would open to undo it is named on its own line.
    /// </summary>
    public CliResult Run(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return Refusal(Usage);
        }

        // One switch and nothing else: an argument the command does not understand is refused
        // rather than ignored, or a human is told a switch he mistyped was applied — and here
        // that would mean believing he registered the development build when he registered the
        // release one (SPEC §11).
        var debug = false;

        if (args.Count > 2)
        {
            return Refusal($"unknown argument '{args[2]}'. {Usage}");
        }

        if (args.Count == 2)
        {
            if (!string.Equals(args[1], McpStdioServer.DebugFlag, StringComparison.Ordinal))
            {
                return Refusal($"unknown argument '{args[1]}'. {Usage}");
            }

            debug = true;
        }

        var installing = args[0] switch
        {
            InstallName => true,
            UninstallName => false,
            _ => (bool?)null,
        };

        if (installing is null)
        {
            return Refusal($"unknown command '{args[0]}'. {Usage}");
        }

        // Which binary is registered is settled by which binary was run, the way the watcher's
        // autostart settles it: the flag chooses the name and the arguments, never the path.
        var name = debug ? DebugServerName : ServerName;

        // The rename of docs/bugs/19 reaches an existing config only here: an install clears
        // what the old name left behind first, so the client never lists one server twice.
        if (installing.Value)
        {
            foreach (var host in _hosts)
            {
                foreach (var legacy in LegacyNames)
                {
                    McpConfigFile.Remove(host, legacy);
                }
            }
        }

        var reports = _hosts
            .Select(host => installing.Value
                ? McpConfigFile.Install(host, name, _executablePath, debug)
                : McpConfigFile.Remove(host, name))
            .ToList();

        return Answer(reports, installing.Value, name, debug);
    }

    /// <summary>
    /// The words the outcomes read as. Plain and past tense, because the command has already
    /// done the thing by the time the line is printed.
    /// </summary>
    private static string Word(McpRegistrationOutcome outcome) => outcome switch
    {
        McpRegistrationOutcome.Registered => "registered",
        McpRegistrationOutcome.Unchanged => "already registered",
        McpRegistrationOutcome.Removed => "removed",
        McpRegistrationOutcome.NothingToRemove => "nothing to remove",
        McpRegistrationOutcome.Absent => "not installed here",
        McpRegistrationOutcome.Refused => "refused",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "unknown outcome"),
    };

    private static CliResult Refusal(string message) =>
        new() { ExitCode = Refused, Stderr = message };

    /// <summary>
    /// The report, and the exit code that goes with it.
    ///
    /// A host we could not write is what makes the code non-zero, whichever verb was asked for:
    /// it is the one outcome the human has to act on. An application that is simply not on this
    /// machine is not a failure — but an <c>install</c> that reached no client at all is, because
    /// otherwise a zero says the agent can read the chat when nothing was registered anywhere.
    /// </summary>
    private CliResult Answer(
        IReadOnlyList<McpRegistrationReport> reports,
        bool installing,
        string serverName,
        bool debug)
    {
        var lines = new List<string>();

        foreach (var report in reports)
        {
            lines.Add($"{report.Host.Name}: {Word(report.Outcome)} — {report.Host.ConfigPath}");

            if (report.Outcome is McpRegistrationOutcome.Refused)
            {
                lines.Add($"  {report.Detail}");
                // The name and the flag of the registration that was actually asked for: a
                // refused install of the development build must not hand out the release
                // snippet, or a human pastes an entry that starts a different server.
                lines.Add(McpConfigFile.Snippet(report.Host, serverName, _executablePath, debug));
            }
            else if (report.Outcome is McpRegistrationOutcome.Absent)
            {
                lines.Add($"  {report.Detail}");
            }
        }

        var refused = reports.Count(report => report.Outcome is McpRegistrationOutcome.Refused);
        var landed = reports.Count(report =>
            report.Outcome is McpRegistrationOutcome.Registered or McpRegistrationOutcome.Unchanged);

        // SPEC §11.1: the configuration is read once, when the client starts. Without this line a
        // human sees "registered", opens the client that was already running, finds no tools and
        // concludes the command lied to him.
        if (installing && landed > 0)
        {
            lines.Add(
                $"Restart the client to pick this up: the MCP configuration is read at start. "
                + $"The server is called '{ServerName}'.");
        }

        var stdout = string.Join('\n', lines);

        if (refused > 0)
        {
            return new CliResult
            {
                ExitCode = Refused,
                Stdout = stdout,
                Stderr = $"{refused.ToString(CultureInfo.InvariantCulture)} of "
                    + $"{reports.Count.ToString(CultureInfo.InvariantCulture)} configuration files "
                    + "were left untouched; see the report above",
            };
        }

        if (installing && landed == 0)
        {
            return new CliResult
            {
                ExitCode = Refused,
                Stdout = stdout,
                Stderr = "nothing was registered: no MCP client of the two this command knows "
                    + "is installed for this user",
            };
        }

        return new CliResult { ExitCode = Success, Stdout = stdout };
    }
}
