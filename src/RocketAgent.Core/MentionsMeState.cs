namespace RocketAgent.Core;

/// <summary>
/// The three states of the <c>mentions_me</c> column (SPEC §9, step 4). Not a flag: <c>@all</c>
/// and <c>@here</c> are entries in <c>mentions[]</c> too, but addressed to the whole channel
/// rather than to the user, and a toast per announcement per channel is exactly the noise this
/// marking exists to avoid.
///
/// The numbers are the values stored in the column and are spelled out for that reason: the
/// column stays <c>INTEGER NOT NULL DEFAULT 0</c> (SPEC §4), the default keeps meaning
/// <see cref="None"/>, and no second column is needed.
/// </summary>
public enum MentionsMeState
{
    /// <summary>Does not concern the user.</summary>
    None = 0,

    /// <summary>
    /// Addressed to him personally — a mention of his own id, one of his teams, a room of kind
    /// <c>d</c>, or a thread he takes part in. The only state that raises a toast and enters the
    /// classification queue (SPEC §9, steps 5–7).
    /// </summary>
    Personal = 1,

    /// <summary>
    /// Addressed to everyone — <c>@all</c> or <c>@here</c>. Counts, but goes into the room's
    /// digest run rather than raising an agent message by message (SPEC §9, §10).
    /// </summary>
    Everyone = 2,
}
