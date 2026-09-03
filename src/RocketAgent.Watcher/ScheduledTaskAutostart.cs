using System.Globalization;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The Windows branch of SPEC §2: a Scheduled Task at logon, plus the Start-Menu shortcut that
/// carries the AUMID. The shortcut is not decoration — without it Windows signs the toast with
/// somebody else's name or does not show it at all — and SPEC §2 puts creating it here, in
/// <c>install</c>, precisely because a registration is happening anyway.
/// </summary>
public sealed class ScheduledTaskAutostart : IAutostart
{
    /// <summary>The scheduler is asked and told through its own command line.</summary>
    public const string Scheduler = "schtasks";

    /// <summary>Name of the logon task, and the same name on every machine.</summary>
    public const string TaskName = "Rocket Agent";

    /// <summary>
    /// The shortcut is made by the shell's own COM object, which is reached from PowerShell —
    /// there is no <c>schtasks</c> for shortcuts, and this is the one thing on Windows that
    /// needs a second tool.
    /// </summary>
    private const string Shell = "powershell";

    /// <summary>Where the Start Menu lives under <see cref="AutostartTarget.UserRoot"/>.</summary>
    private static readonly string[] StartMenu =
        ["Microsoft", "Windows", "Start Menu", "Programs"];

    private readonly AutostartTarget _target;
    private readonly ICommandLauncher _launcher;
    private readonly ILogSink _log;

    /// <summary>
    /// Whether this instance has already written the registration. SPEC §11 wants a second
    /// <c>install</c> to leave one registration and not to fail: between two processes that is
    /// what <c>/f</c> on the create does — it replaces the task instead of refusing — and inside
    /// one process this keeps the scheduler from being told to do the same work twice.
    /// </summary>
    private bool _registered;

    public ScheduledTaskAutostart(AutostartTarget target, ICommandLauncher launcher, ILogSink log)
    {
        _target = target;
        _launcher = launcher;
        _log = log;
    }

    /// <summary>The Start-Menu shortcut of SPEC §2, under the user root it was handed.</summary>
    private string ShortcutPath =>
        Path.Combine([_target.UserRoot, .. StartMenu, ToastIdentity.ShortcutFileName]);

    /// <summary>
    /// <c>schtasks /query</c> on the one task name. A non-zero code is the scheduler saying it
    /// has never heard of it, which is the ordinary answer before the first install and not a
    /// refusal.
    /// </summary>
    public async Task<bool> IsInstalledAsync(CancellationToken cancellationToken = default) =>
        await _launcher.RunAsync(
            new ExternalCommand { FileName = Scheduler, Arguments = ["/query", "/tn", TaskName] },
            cancellationToken) == 0;

    /// <summary>
    /// The logon task and the shortcut, in that order (SPEC §2, §11).
    ///
    /// <c>onlogon</c> and not <c>onstart</c> and not a timer: the watcher is a per-user
    /// collector holding that user's token, so it has no business running before anybody has
    /// logged in.
    /// </summary>
    public async Task InstallAsync(CancellationToken cancellationToken = default)
    {
        if (_registered)
        {
            _log.Write(LogLevel.Info, $"logon task '{TaskName}' was registered a moment ago, left alone");
        }
        else
        {
            await RunAsync(
                new ExternalCommand
                {
                    FileName = Scheduler,
                    Arguments =
                    [
                        "/create",
                        "/tn", TaskName,

                        // The scheduler re-reads this value itself, so the path is quoted inside
                        // the argument rather than left to the argument list.
                        "/tr", $"\"{_target.ExecutablePath}\"",
                        "/sc", "onlogon",

                        // SPEC §11: a repeat replaces the task instead of being refused, which
                        // is what makes a second install one registration and not an error.
                        "/f",
                    ],
                },
                cancellationToken);

            _registered = true;
            _log.Write(LogLevel.Info, $"logon task '{TaskName}' registered for {_target.ExecutablePath}");
        }

        // SPEC §2: «ярлык с AUMID нужен при любом способе». Made on every install and not only
        // on the first: a task that survived from an earlier version can still be missing the
        // shortcut, and then the toast goes out under somebody else's name.
        await RunAsync(Shortcut(), cancellationToken);
    }

    /// <summary>
    /// SPEC §11: the registration goes away, and a machine that never had one is the state the
    /// caller asked for rather than an error. The shortcut stays: it is what the toast is signed
    /// by, and <c>uninstall</c> takes the autostart away, not the client.
    /// </summary>
    public async Task UninstallAsync(CancellationToken cancellationToken = default)
    {
        if (!await IsInstalledAsync(cancellationToken))
        {
            _log.Write(LogLevel.Info, $"no logon task '{TaskName}' to remove");
            return;
        }

        await RunAsync(
            new ExternalCommand
            {
                FileName = Scheduler,
                Arguments = ["/delete", "/tn", TaskName, "/f"],
            },
            cancellationToken);

        _registered = false;
        _log.Write(LogLevel.Info, $"logon task '{TaskName}' removed");
    }

    /// <summary>
    /// The Start-Menu shortcut and the AUMID it is meant to carry (SPEC §2).
    ///
    /// The script holds no double quote on purpose: it travels to <c>powershell</c> as one
    /// argument, and a quote inside it would have to survive two different unquoting rules on
    /// the way.
    ///
    /// SPEC §2 says the AUMID is on the shortcut; stamping a <c>.lnk</c> property from a command
    /// line would need shell interop that does not fit into one, so the id is registered where
    /// an unpackaged app declares it — <c>HKCU\Software\Classes\AppUserModelId</c> — beside the
    /// shortcut that puts the client into the Start Menu.
    /// </summary>
    private ExternalCommand Shortcut() => new()
    {
        FileName = Shell,
        Arguments =
        [
            "-NoProfile",
            "-NonInteractive",
            "-Command",
            string.Join(
                '\n',
                "$ErrorActionPreference = 'Stop'",
                $"$link = {Literal(ShortcutPath)}",
                "New-Item -ItemType Directory -Force -Path (Split-Path -Parent $link) | Out-Null",
                "$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)",
                $"$shortcut.TargetPath = {Literal(_target.ExecutablePath)}",
                "$shortcut.Save()",
                $@"$aumid = 'HKCU:\Software\Classes\AppUserModelId\{WindowsToastDisplay.Aumid}'",
                "New-Item -Path $aumid -Force | Out-Null",
                $"Set-ItemProperty -Path $aumid -Name DisplayName -Value {Literal(TaskName)}"),
        ],
    };

    /// <summary>
    /// A PowerShell literal string. The one character it has to be protected from is its own
    /// quote, and a user folder may well hold one.
    /// </summary>
    private static string Literal(string text) =>
        $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";

    /// <summary>
    /// One command that has to have worked. A refusal carries the command and the code, because
    /// <c>install</c> answers non-zero with the reason on stderr (SPEC §11) and "it did not
    /// work" is not a reason.
    /// </summary>
    private async Task RunAsync(ExternalCommand command, CancellationToken cancellationToken)
    {
        var code = await _launcher.RunAsync(command, cancellationToken);

        if (code != 0)
        {
            throw new InvalidOperationException(
                $"'{command.FileName}' exited with {code.ToString(CultureInfo.InvariantCulture)}");
        }
    }
}
