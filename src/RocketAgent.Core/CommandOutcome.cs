namespace RocketAgent.Core;

/// <summary>
/// What running an <see cref="ExternalCommand"/> came to: the exit code, and whatever the
/// command said about it (docs/bugs/05).
///
/// The text travels because the code alone is not a reason. Measured on 25 September, running
/// <c>rocket-watcher install</c> without administrator rights:
///
/// <code>
/// install was refused: 'schtasks' exited with 1
/// </code>
///
/// <c>schtasks</c> had said «Access is denied.» on its error pipe, and the launcher had read it
/// — and then handed back an integer. The one sentence that would have told the person what to
/// do next was thrown away one line after it was in hand.
/// </summary>
public sealed record CommandOutcome
{
    public required int ExitCode { get; init; }

    /// <summary>
    /// What the command wrote to its error pipe, trimmed, or empty when it wrote nothing. Not
    /// null for the absent case: a caller composing a message out of this should not have to
    /// think about which of two empties it got.
    /// </summary>
    public required string Error { get; init; }

    /// <summary>The command with the reason, for a refusal a person reads.</summary>
    public string Describe(string fileName) =>
        $"'{fileName}' exited with {ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
        + (Error.Length > 0 ? $": {Error}" : string.Empty);
}
