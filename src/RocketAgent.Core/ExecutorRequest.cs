namespace RocketAgent.Core;

/// <summary>
/// The input of step 2 (SPEC §10). Started only for <see cref="CategoryMode.Execute"/> and
/// <see cref="CategoryMode.Ask"/>, and only after the classifier has answered — this is the only
/// half of the pipeline that does anything outward.
/// </summary>
public sealed record ExecutorRequest
{
    /// <summary><c>[agent] executor</c>, verbatim from the settings.</summary>
    public required string Command { get; init; }

    public required CachedMessage Message { get; init; }

    /// <summary>The category the classifier named, with the mode that let this step run.</summary>
    public required AgentCategory Category { get; init; }
}
