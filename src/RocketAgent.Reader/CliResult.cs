namespace RocketAgent.Reader;

/// <summary>
/// The answer of one CLI run (SPEC §11): the exit code plus the two streams, kept apart because
/// the caller reads them apart. Zero on success, non-zero on a refusal, and the text of the
/// refusal on <see cref="Stderr"/> — a caller parsing the transcript out of stdout must never
/// find an error message mixed into it.
/// </summary>
public sealed record CliResult
{
    public required int ExitCode { get; init; }

    /// <summary>The rendered answer, in the one output format of SPEC §11.</summary>
    public string Stdout { get; init; } = string.Empty;

    /// <summary>The refusal, in the words the core refused with. Empty on success.</summary>
    public string Stderr { get; init; } = string.Empty;
}
