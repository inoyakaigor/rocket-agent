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
    /// Whether this build carries the native toast API at all — false in the framework-neutral
    /// build of the two this project produces (SPEC §2). It is a property of the binary and not
    /// of the machine: the same source compiled for the windows framework answers true.
    ///
    /// It exists because the two builds are told apart by a folder name and nothing else. A
    /// watcher started from the wrong one collects messages perfectly and raises no toast, and
    /// says so only in the log, one line per notification — which reads as «уведомлений нет» and
    /// not as «этот бинарник их не умеет». Measured: that is exactly how a live run went.
    /// </summary>
    public static bool ToastsAvailable =>
#if WINDOWS
        true;
#else
        false;
#endif

    /// <summary>
    /// The toast tool of SPEC §2: the native API on Windows, <c>osascript</c> on macOS,
    /// <c>notify-send</c> on Linux.
    ///
    /// The Windows branch takes no launcher: SPEC §2 has it reach the native API and not a
    /// command line — a composition that reached for PowerShell there would be the decision the
    /// spec has just reversed.
    /// </summary>
    /// <param name="pictures">
    /// The pictures extracted out of the binary at startup (<see cref="IconAsset"/>). Required
    /// and not defaulted on purpose: two of the three branches put one on the toast, and a
    /// composition root that forgot them has to fail to compile rather than show pictureless
    /// toasts at three in the morning with nobody told why.
    ///
    /// macOS takes no picture at all — <c>osascript display notification</c> has nowhere to put
    /// one (SPEC §2) — so the argument goes unused on that branch, which is the honest shape of
    /// the limitation rather than a sign it is in the wrong place.
    /// </param>
    public static IToastDisplay ToastDisplay(
        HostPlatform platform,
        ICommandLauncher launcher,
        ToastPictures pictures) =>
        platform switch
        {
            HostPlatform.Windows => new WindowsToastDisplay(pictures),
            HostPlatform.MacOs => new CommandToastDisplay(new OsascriptToast(), launcher),
            HostPlatform.Linux => new CommandToastDisplay(new NotifySendToast(pictures), launcher),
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
