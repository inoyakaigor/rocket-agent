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
    /// What the registration is called in the client's list. Stable, because it is what a human
    /// sees beside the tools and what he would type to remove it by hand — renaming it later
    /// would leave the old entry behind in every config the command has already written.
    /// </summary>
    public const string ServerName = "rocket-agent";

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

    private static string Usage => $"usage: rocket-reader {InstallName}|{UninstallName}";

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

        // Nothing else is accepted after the verb: an argument the command does not understand
        // is refused rather than ignored, or a human is told a switch he mistyped was applied
        // (SPEC §11).
        if (args.Count > 1)
        {
            return Refusal($"unknown argument '{args[1]}'. {Usage}");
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

        var reports = _hosts
            .Select(host => installing.Value
                ? McpConfigFile.Install(host, ServerName, _executablePath)
                : McpConfigFile.Remove(host, ServerName))
            .ToList();

        return Answer(reports, installing.Value);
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
    private CliResult Answer(IReadOnlyList<McpRegistrationReport> reports, bool installing)
    {
        var lines = new List<string>();

        foreach (var report in reports)
        {
            lines.Add($"{report.Host.Name}: {Word(report.Outcome)} — {report.Host.ConfigPath}");

            if (report.Outcome is McpRegistrationOutcome.Refused)
            {
                lines.Add($"  {report.Detail}");
                lines.Add(McpConfigFile.Snippet(report.Host, ServerName, _executablePath));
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
