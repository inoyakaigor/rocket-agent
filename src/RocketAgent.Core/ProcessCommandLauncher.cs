using System.Diagnostics;
using System.Globalization;

namespace RocketAgent.Core;

/// <summary>
/// The real <see cref="ICommandLauncher"/> — <see cref="Process"/> and nothing else. Kept as
/// thin as it can be for the same reason <see cref="ProcessAgentRunner"/> is: this is the half
/// no test covers, so there must be as little of it as possible.
/// </summary>
public sealed class ProcessCommandLauncher : ICommandLauncher
{
    private readonly ILogSink _log;

    public ProcessCommandLauncher(ILogSink log) => _log = log;

    /// <summary>
    /// Runs the command to completion and hands back its exit code. The arguments are passed as
    /// a list and never as one line, so no quoting rule has to be invented here (SPEC §2).
    ///
    /// A tool that is not installed at all makes <see cref="Process.Start(ProcessStartInfo)"/>
    /// throw, and the exception is left to travel: SPEC §2 answers it with a log line one level
    /// up, in the queue, and swallowing it here would hide the same case from the autostart
    /// managers, which do have to notice it.
    /// </summary>
    public async Task<CommandOutcome> RunAsync(ExternalCommand command, CancellationToken cancellationToken = default)
    {
        // Resolved like a shell resolves it, the same as the agent's own command (SPEC §3):
        // these names are ours rather than the user's, so today every one of them is an .exe or
        // a real binary — but a tool that ships as a .cmd would fail here for a reason that has
        // nothing to do with the tool.
        var start = new ProcessStartInfo(ExecutablePath.Resolve(command.FileName))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (var argument in command.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException($"'{command.FileName}' could not be started");

        // Both pipes are drained before waiting: a command that fills one of them while nobody
        // reads it blocks on the write and never reaches its own exit.
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);

        await Task.WhenAll(output, errors);
        await process.WaitForExitAsync(cancellationToken);

        var outcome = new CommandOutcome
        {
            ExitCode = process.ExitCode,
            Error = errors.Result.Trim(),
        };

        // The same sentence, and here it is only a trace: what a caller does with a failure is
        // the caller's to decide, and the one that refuses now has the reason to put in its
        // refusal instead of reading it back out of a log (docs/bugs/05).
        _log.Write(LogLevel.Debug, outcome.Describe(command.FileName));

        return outcome;
    }
}
