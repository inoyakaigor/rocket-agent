namespace RocketAgent.Core;

/// <summary>
/// The input of step 1 when the reason for the run is the summary and not a personal message
/// (SPEC §10): a batch of everything a <see cref="RoomAttention.Digest"/> room accumulated over
/// <c>digest_hours</c>, classified in one call.
///
/// Its own type and not a <see cref="ClassifierRequest"/> with a list bolted on: a personal run
/// always has exactly one message and the two inputs are told apart by shape rather than by a
/// field being null. There is no field here through which the classifier could act — the split
/// of SPEC §10 holds for the summary exactly as it holds for a personal message.
/// </summary>
public sealed record DigestRequest
{
    /// <summary><c>[agent] classifier</c>, verbatim from the settings.</summary>
    public required string Command { get; init; }

    /// <summary>The room the summary is about — one run per room, never per message.</summary>
    public required Room Room { get; init; }

    /// <summary>
    /// What actually goes in, already cut to <c>digest_max</c> (SPEC §3, §10).
    /// </summary>
    public required IReadOnlyList<CachedMessage> Messages { get; init; }

    /// <summary>
    /// How many the room accumulated over the period, before the cut. Carried even when nothing
    /// was cut, because the two numbers together are what the report has to state: a summary
    /// shortened in silence lies about how much of the period it covers (SPEC §10).
    /// </summary>
    public required int AccumulatedMessages { get; init; }

    public required IReadOnlyList<AgentCategory> Categories { get; init; }
}
