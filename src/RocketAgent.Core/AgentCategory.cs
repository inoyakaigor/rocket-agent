namespace RocketAgent.Core;

/// <summary>
/// One <c>[category.*]</c> section of <c>settings.ini</c> (SPEC §3). The name comes off the
/// section header, and the description is not decoration: it is what the classifier is given to
/// tell the categories apart (SPEC §10), so a category without one is meaningless and is refused
/// at read time.
/// </summary>
public sealed record AgentCategory
{
    /// <summary>
    /// The name a run carries when the classifier named nothing we know (SPEC §10). Not a
    /// category: it never appears in <c>settings.ini</c>, has no <c>mode</c>, and the watcher
    /// never writes it into the file — a new category is added by the user himself, after an
    /// explicit question.
    /// </summary>
    public const string Unclassified = "unclassified";

    /// <summary>The part after <c>category.</c> in the section header.</summary>
    public required string Name { get; init; }

    /// <summary>What goes into the classifier prompt (SPEC §10).</summary>
    public required string Description { get; init; }

    public required CategoryMode Mode { get; init; }
}
