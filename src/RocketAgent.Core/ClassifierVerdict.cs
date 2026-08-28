namespace RocketAgent.Core;

/// <summary>
/// What step 1 of SPEC §10 answers — the JSON <c>category</c> plus <c>reason</c>. The name is
/// taken as the classifier gave it: deciding whether it is one of ours belongs to the pipeline,
/// since a name outside the list and an explicit <c>unclassified</c> end the same way (SPEC §10).
/// </summary>
public sealed record ClassifierVerdict
{
    public required string Category { get; init; }

    /// <summary>The short explanation; it becomes the <c>report</c> of an unclassified run.</summary>
    public required string Reason { get; init; }
}
