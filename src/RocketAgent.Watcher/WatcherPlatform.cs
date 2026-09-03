namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The composition root of the platform branches of SPEC §2 — the one place that turns "which
/// system is this" into "which toast and which service manager". Chosen once, when the watcher
/// is put together, and never again: below this point everything holds an interface, which is
/// what keeps the branching from spreading and the tests deterministic (SPEC §2).
///
/// The system is an argument and not something read in here, so a test can ask for the macOS
/// wiring while running on Windows.
/// </summary>
public static class WatcherPlatform
{
    /// <summary>
    /// The toast tool of SPEC §2: the native API on Windows, <c>osascript</c> on macOS,
    /// <c>notify-send</c> on Linux.
    ///
    /// The Windows branch takes no launcher: SPEC §2 has it reach the native API and not a
    /// command line — a composition that reached for PowerShell there would be the decision the
    /// spec has just reversed.
    /// </summary>
    public static IToastDisplay ToastDisplay(HostPlatform platform, ICommandLauncher launcher) =>
        platform switch
        {
            HostPlatform.Windows => new WindowsToastDisplay(),
            HostPlatform.MacOs => new CommandToastDisplay(new OsascriptToast(), launcher),
            HostPlatform.Linux => new CommandToastDisplay(new NotifySendToast(), launcher),
            _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "no toast for this system"),
        };

    /// <summary>
    /// The service manager of SPEC §2: Scheduled Task on Windows, LaunchAgent on macOS, systemd
    /// user unit on Linux.
    /// </summary>
    public static IAutostart Autostart(
        HostPlatform platform,
        AutostartTarget target,
        ICommandLauncher launcher,
        ILogSink log) =>
        platform switch
        {
            HostPlatform.Windows => new ScheduledTaskAutostart(target, launcher, log),
            HostPlatform.MacOs => new LaunchAgentAutostart(target, launcher, log),
            HostPlatform.Linux => new SystemdUserAutostart(target, launcher, log),
            _ => throw new ArgumentOutOfRangeException(
                nameof(platform),
                platform,
                "no service manager for this system"),
        };
}
