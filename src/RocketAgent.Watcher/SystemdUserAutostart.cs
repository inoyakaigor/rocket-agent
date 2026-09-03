using System.Globalization;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The Linux branch of SPEC §2: a systemd user unit under
/// <c>~/.config/systemd/user</c>, enabled through <c>systemctl --user</c>.
/// </summary>
public sealed class SystemdUserAutostart : IAutostart
{
    public const string Control = "systemctl";

    public const string UnitName = "rocket-agent.service";

    private static readonly string[] UnitsFolder = [".config", "systemd", "user"];

    private readonly AutostartTarget _target;
    private readonly ICommandLauncher _commands;
    private readonly ILogSink _log;

    public SystemdUserAutostart(AutostartTarget target, ICommandLauncher commands, ILogSink log)
    {
        _target = target;
        _commands = commands;
        _log = log;
    }

    /// <summary>
    /// <c>~/.config/systemd/user/rocket-agent.service</c>, under the user root it was handed —
    /// nothing here reads the real home folder (SPEC §2).
    /// </summary>
    private string UnitPath => Path.Combine([_target.UserRoot, .. UnitsFolder, UnitName]);

    /// <summary>
    /// The unit file is the registration: <c>systemctl --user enable</c> only makes a link to
    /// what is written there, so the file being on disk is the thing to ask about.
    /// </summary>
    public Task<bool> IsInstalledAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(UnitPath));

    /// <summary>
    /// Writes the unit, reloads the user manager and enables it. Idempotent (SPEC §11):
    /// <c>enable</c> of an already enabled unit is a no-op for systemd, so a second install
    /// leaves one registration and does not fail.
    /// </summary>
    public async Task InstallAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UnitPath)!);
        await File.WriteAllTextAsync(UnitPath, Unit(), cancellationToken);

        // systemd reads its units once and caches them, so a rewritten file is not seen until
        // it is told to look again.
        await RunAsync(Command("daemon-reload"), cancellationToken);
        await RunAsync(Command("enable", UnitName), cancellationToken);

        _log.Write(LogLevel.Info, $"user unit '{UnitName}' enabled for {_target.ExecutablePath}");
    }

    /// <summary>
    /// SPEC §11: disables and deletes, and a machine that never had the unit is the state the
    /// caller asked for rather than an error.
    /// </summary>
    public async Task UninstallAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(UnitPath))
        {
            _log.Write(LogLevel.Info, $"no user unit '{UnitName}' to remove");
            return;
        }

        // The disable code is not checked: a unit that was never enabled is exactly the state
        // being asked for, and systemctl says so with a non-zero code.
        await _commands.RunAsync(Command("disable", UnitName), cancellationToken);
        File.Delete(UnitPath);
        await _commands.RunAsync(Command("daemon-reload"), cancellationToken);

        _log.Write(LogLevel.Info, $"user unit '{UnitName}' removed");
    }

    /// <summary>
    /// <c>--user</c> on every call: the watcher is a per-user collector holding that user's
    /// token, so nothing here belongs in the system manager (SPEC §2).
    /// </summary>
    private static ExternalCommand Command(params string[] verb) => new()
    {
        FileName = Control,
        Arguments = ["--user", .. verb],
    };

    /// <summary>
    /// The smallest unit that starts one program at logon. <c>default.target</c> and not
    /// <c>multi-user.target</c>: a user unit is wanted by the user's own session.
    /// </summary>
    private string Unit() =>
        $"""
         [Unit]
         Description=Rocket Agent watcher

         [Service]
         Type=simple
         ExecStart={_target.ExecutablePath}

         [Install]
         WantedBy=default.target

         """;

    private async Task RunAsync(ExternalCommand command, CancellationToken cancellationToken)
    {
        var code = await _commands.RunAsync(command, cancellationToken);

        if (code != 0)
        {
            throw new InvalidOperationException(
                $"'{command.FileName}' exited with {code.ToString(CultureInfo.InvariantCulture)}");
        }
    }
}
