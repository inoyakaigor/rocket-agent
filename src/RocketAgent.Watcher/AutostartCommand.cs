namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// <c>rocket-watcher install</c> and <c>rocket-watcher uninstall</c> (SPEC §2, §11) — the watcher
/// registering itself at logon and taking the registration away again.
///
/// Human commands, like <c>set-room</c>, and for the same reason they are not carried out to the
/// MCP surface: an agent reading untrusted message text has no business installing or removing a
/// service on the machine it runs on.
/// </summary>
public sealed class AutostartCommand
{
    public const string InstallName = "install";

    public const string UninstallName = "uninstall";

    private readonly IAutostart _autostart;
    private readonly ILogSink _log;

    public AutostartCommand(IAutostart autostart, ILogSink log)
    {
        _autostart = autostart;
        _log = log;
    }

    private static string Usage => $"usage: rocket-watcher {InstallName}|{UninstallName}";

    /// <summary>
    /// Applies one of the two verbs. Success is exit code zero and a refusal is non-zero with the
    /// reason on stderr (SPEC §11) — an install that failed and answered zero would be a human
    /// who thinks the collector comes up at the next logon and finds out days later that it does
    /// not.
    ///
    /// Both verbs are idempotent: a second <c>install</c> leaves one registration, and an
    /// <c>uninstall</c> of something never installed is the state that was asked for.
    /// </summary>
    public async Task<WatcherCliResult> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        if (args.Count == 0)
        {
            return Refusal(Usage);
        }

        var verb = args[0];

        // Nothing else is accepted after the verb: an argument the command does not understand
        // is refused rather than ignored, or a human would be told a switch he mistyped had
        // been applied (SPEC §11).
        if (args.Count > 1)
        {
            return Refusal($"unknown argument '{args[1]}'. {Usage}");
        }

        try
        {
            switch (verb)
            {
                case InstallName:
                    await _autostart.InstallAsync(cancellationToken);
                    return Done($"{InstallName}: the watcher starts at logon");

                case UninstallName:
                    await _autostart.UninstallAsync(cancellationToken);
                    return Done($"{UninstallName}: the watcher no longer starts at logon");

                default:
                    return Refusal($"unknown command '{verb}'. {Usage}");
            }
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            // SPEC §11: the reason and not just the code. A service manager that said no is the
            // one thing the human can act on, and it is only ever said once.
            _log.Write(LogLevel.Error, $"{verb} was refused: {failure.Message}");
            return Refusal(failure.Message);
        }
    }

    private WatcherCliResult Done(string line)
    {
        _log.Write(LogLevel.Info, line);
        return new WatcherCliResult { ExitCode = 0, Stdout = line };
    }

    /// <summary>A refusal: non-zero code and the reason on stderr (SPEC §11).</summary>
    private static WatcherCliResult Refusal(string reason) =>
        new() { ExitCode = 1, Stderr = reason };
}
