namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The third platform branch of SPEC §2 — the service manager that starts the watcher at logon.
/// Scheduled Task on Windows, LaunchAgent on macOS, systemd user unit on Linux, and no fourth.
///
/// Behind an interface exactly like the toast: what <c>install</c> and <c>uninstall</c> mean —
/// exit codes, a second install, an uninstall of something that was never installed — is
/// decidable without a scheduler, and a test that registered a real logon task would be a test
/// that changes the machine it runs on.
/// </summary>
public interface IAutostart
{
    /// <summary>Whether the watcher is registered to start at logon right now.</summary>
    Task<bool> IsInstalledAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers the watcher at logon. Idempotent (SPEC §11): a second call leaves one
    /// registration and is not a failure — a human who is not sure re-runs the command, and a
    /// second entry would mean two collectors over one database.
    /// </summary>
    Task InstallAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the registration away. Idempotent as well: nothing to remove is the state the
    /// caller asked for, not an error.
    /// </summary>
    Task UninstallAsync(CancellationToken cancellationToken = default);
}
