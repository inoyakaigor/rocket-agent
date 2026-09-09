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

    /// <summary>
    /// <c>executor_args</c> — what is appended to <c>[agent] executor</c> when the classifier
    /// names this category, and nothing at all by default (SPEC §3, §10).
    ///
    /// This is where the executor's permissions live, and they belong to the category rather
    /// than to the command because that is the only place the difference is written down: the
    /// same command runs for every category, and it is the category that says how much trust the
    /// run carries — <c>execute</c> was granted it by the user, <c>ask</c> only gathers context.
    ///
    /// The value is the argument text itself and not a list of tool names, because the client
    /// does not know which program <c>[agent] executor</c> points at — the same reason it reads
    /// the answer by its shape rather than by vendor. Whatever flag that program spells its
    /// allow-list with, the user writes it here and we append it verbatim.
    /// </summary>
    public string ExecutorArgs { get; init; } = string.Empty;
}
