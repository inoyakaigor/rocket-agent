namespace RocketAgent.Core;

/// <summary>
/// The two columns of the SPEC §5 table, plus the one that also carries a pause. Refusal of
/// access and refusal of service must never be merged: both arrive as an unsuccessful
/// response and the reactions are opposite.
/// </summary>
public enum ServerFailureKind
{
    /// <summary>
    /// <c>400</c> with <c>errorType: error-not-allowed</c>, or <c>403</c> on a specific room:
    /// the room's refusal count goes up, and the third in a row clears <c>accessible</c>.
    /// </summary>
    AccessRefused,

    /// <summary>
    /// <c>429</c>: the tick over this room is skipped, the refusal count is untouched, and the
    /// client pauses until <c>Retry-After</c> or <c>X-Ratelimit-Reset</c>.
    /// </summary>
    RateLimited,

    /// <summary>
    /// <c>5xx</c>, a network failure or a timeout: the tick over this room is skipped and the
    /// refusal count is untouched. A burst of these must not push live rooms out of rotation.
    /// </summary>
    Unavailable,
}
