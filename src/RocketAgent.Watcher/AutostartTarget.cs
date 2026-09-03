namespace RocketAgent.Watcher;

/// <summary>
/// What is being registered and where the registration goes. Both are passed in and neither is
/// read from the environment down here: SPEC §2 has the root decided once at start, and a test
/// that let the implementation find the real Start Menu or the real <c>~/Library</c> would be a
/// test that installs an autostart on the machine running it.
/// </summary>
public sealed record AutostartTarget
{
    /// <summary>Full path of <c>rocket-watcher</c> as the service manager will start it.</summary>
    public required string ExecutablePath { get; init; }

    /// <summary>
    /// The per-user folder the registration is written under: <c>%APPDATA%</c> on Windows (the
    /// Start Menu lives below it), the home folder on macOS and Linux.
    /// </summary>
    public required string UserRoot { get; init; }
}
