namespace RocketAgent.Core;

/// <summary>
/// The input of step 2 (SPEC §10). Started only for <see cref="CategoryMode.Execute"/> and
/// <see cref="CategoryMode.Ask"/>, and only after the classifier has answered — this is the only
/// half of the pipeline that does anything outward.
/// </summary>
public sealed record ExecutorRequest
{
    /// <summary>
    /// <c>[agent] executor</c> with this category's <c>executor_args</c> appended — see
    /// <see cref="AgentSettings.ExecutorFor"/>. Both halves come out of the ini verbatim.
    /// </summary>
    public required string Command { get; init; }

    public required CachedMessage Message { get; init; }

    /// <summary>The category the classifier named, with the mode that let this step run.</summary>
    public required AgentCategory Category { get; init; }

    /// <inheritdoc cref="ClassifierRequest.Conversation"/>
    /// <remarks>
    /// Handed to this step as well as to the classifier, and for a stronger reason: the executor
    /// is the half that acts. Acting on the last line of an exchange it cannot see is how it
    /// answers the wrong question with real consequences.
    /// </remarks>
    public IReadOnlyList<CachedMessage> Conversation { get; init; } = [];
}
