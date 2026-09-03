using System.Globalization;

namespace RocketAgent.Core;

/// <summary>
/// Showing a toast by starting the system tool — macOS and Linux both (SPEC §2). One class for
/// the two, because only the command line differs: a second copy of "build the line, start it,
/// look at the exit code" would be a second place for the rule about a missing tool to drift.
/// </summary>
public sealed class CommandToastDisplay : IToastDisplay
{
    private readonly IToastCommand _command;
    private readonly ICommandLauncher _launcher;

    public CommandToastDisplay(IToastCommand command, ICommandLauncher launcher)
    {
        _command = command;
        _launcher = launcher;
    }

    /// <summary>The command this display would start for the given toast.</summary>
    public ExternalCommand CommandFor(Notification notification) => _command.For(notification);

    /// <summary>
    /// Starts the tool and refuses on anything that is not a clean exit. Both failures — a tool
    /// that is not installed at all, which throws out of the launcher, and one that ran and said
    /// no — leave this method as an exception, because what to do about them is one decision and
    /// it belongs in <see cref="NotificationQueue.DrainAsync"/> (SPEC §2).
    /// </summary>
    public async Task ShowAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        var command = CommandFor(notification);
        var code = await _launcher.RunAsync(command, cancellationToken);

        if (code != 0)
        {
            throw new InvalidOperationException(
                $"'{command.FileName}' exited with {code.ToString(CultureInfo.InvariantCulture)}");
        }
    }
}
