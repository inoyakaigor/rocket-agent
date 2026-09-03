namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// Every <see cref="ExternalCommand"/> the client would have started, recorded instead of
/// started (SPEC §2). No test in this suite spawns a process: what is being checked is which
/// command and which arguments were chosen, and a test that actually ran <c>notify-send</c> or
/// <c>schtasks</c> would be a test that changes the machine it runs on.
/// </summary>
internal sealed class RecordingLauncher : ICommandLauncher
{
    public List<ExternalCommand> Started { get; } = [];

    /// <summary>What the command answers with. Zero — success — by default.</summary>
    public Func<ExternalCommand, int> ExitCode { get; set; } = _ => 0;

    /// <summary>
    /// The tool that is not installed at all: <see cref="System.Diagnostics.Process"/> throws
    /// rather than returning a code, and SPEC §2 makes that a log line and not a refusal.
    /// </summary>
    public Exception? Failure { get; set; }

    /// <summary>Every command that went to the given executable.</summary>
    public IReadOnlyList<ExternalCommand> To(string fileName) =>
        Started.Where(command => command.FileName.Contains(fileName, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The whole command line as one string — executable plus arguments.</summary>
    public static string Line(ExternalCommand command) =>
        string.Join(' ', [command.FileName, .. command.Arguments]);

    public Task<int> RunAsync(ExternalCommand command, CancellationToken cancellationToken = default)
    {
        Started.Add(command);

        return Failure is null
            ? Task.FromResult(ExitCode(command))
            : Task.FromException<int>(Failure);
    }
}
