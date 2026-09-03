using System.Globalization;
using System.Security;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The macOS branch of SPEC §2: a LaunchAgent plist under <c>~/Library/LaunchAgents</c>, loaded
/// through <c>launchctl</c>.
/// </summary>
public sealed class LaunchAgentAutostart : IAutostart
{
    public const string Launcher = "launchctl";

    /// <summary>The agent's label, which is also the name of its plist.</summary>
    public const string Label = "tech.igorzviagintsev.rocket-agent";

    private static readonly string[] AgentsFolder = ["Library", "LaunchAgents"];

    private readonly AutostartTarget _target;
    private readonly ICommandLauncher _commands;
    private readonly ILogSink _log;

    public LaunchAgentAutostart(AutostartTarget target, ICommandLauncher commands, ILogSink log)
    {
        _target = target;
        _commands = commands;
        _log = log;
    }

    /// <summary>
    /// <c>~/Library/LaunchAgents/&lt;label&gt;.plist</c>, under the user root it was handed —
    /// nothing here reads the real home folder (SPEC §2).
    /// </summary>
    private string PlistPath =>
        Path.Combine([_target.UserRoot, .. AgentsFolder, $"{Label}.plist"]);

    /// <summary>
    /// The plist is the registration: <c>launchctl</c> only loads what is written there, so the
    /// file being on disk is the thing to ask about.
    /// </summary>
    public Task<bool> IsInstalledAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(PlistPath));

    /// <summary>
    /// Writes the plist and loads it. Idempotent (SPEC §11): the file is overwritten and
    /// <c>-w</c> makes the load the state that survives a restart, so a second install leaves
    /// one agent.
    /// </summary>
    public async Task InstallAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PlistPath)!);
        await File.WriteAllTextAsync(PlistPath, Plist(), cancellationToken);

        // Unloaded first so a definition left by an earlier version is not the one still
        // running: launchctl keeps what it loaded, not what is on disk.
        await _commands.RunAsync(Control("unload"), cancellationToken);
        await RunAsync(Control("load"), cancellationToken);

        _log.Write(LogLevel.Info, $"launch agent '{Label}' loaded for {_target.ExecutablePath}");
    }

    /// <summary>
    /// SPEC §11: unloads and deletes, and a machine that never had the agent is the state the
    /// caller asked for rather than an error.
    /// </summary>
    public async Task UninstallAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(PlistPath))
        {
            _log.Write(LogLevel.Info, $"no launch agent '{Label}' to remove");
            return;
        }

        // The unload code is not checked: an agent that was never loaded is exactly the state
        // being asked for, and launchctl says so with a non-zero code.
        await _commands.RunAsync(Control("unload"), cancellationToken);
        File.Delete(PlistPath);

        _log.Write(LogLevel.Info, $"launch agent '{Label}' removed");
    }

    private ExternalCommand Control(string verb) => new()
    {
        // -w writes the wanted state down, so the agent comes back at the next logon rather
        // than only in this session (SPEC §2).
        FileName = Launcher,
        Arguments = [verb, "-w", PlistPath],
    };

    /// <summary>
    /// The smallest plist that starts one program at logon: the label, the program and
    /// <c>RunAtLoad</c>. No <c>KeepAlive</c> — the watcher ends when the user ends it, and
    /// restarting a client somebody stopped on purpose is not what SPEC §2 asks for.
    /// </summary>
    private string Plist() =>
        $"""
         <?xml version="1.0" encoding="UTF-8"?>
         <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
         <plist version="1.0">
         <dict>
             <key>Label</key>
             <string>{SecurityElement.Escape(Label)}</string>
             <key>ProgramArguments</key>
             <array>
                 <string>{SecurityElement.Escape(_target.ExecutablePath)}</string>
             </array>
             <key>RunAtLoad</key>
             <true/>
         </dict>
         </plist>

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
