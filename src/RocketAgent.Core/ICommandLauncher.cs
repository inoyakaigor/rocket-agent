namespace RocketAgent.Core;

/// <summary>
/// Starting an <see cref="ExternalCommand"/>. Behind an interface for the same reason
/// <see cref="IAgentRunner"/> is: a test that had to spawn <c>notify-send</c> or
/// <c>schtasks</c> to check which command was chosen would be checking the machine, and on a
/// build agent it would be checking a machine that has neither.
/// </summary>
public interface ICommandLauncher
{
    /// <summary>
    /// Runs the command to completion and hands back its exit code together with what it said
    /// on the way out (docs/bugs/05). Throws when the command cannot be started at all — a tool
    /// that is not installed is exactly that case, and SPEC §2 answers it with a log line rather
    /// than a stop.
    /// </summary>
    Task<CommandOutcome> RunAsync(ExternalCommand command, CancellationToken cancellationToken = default);
}
