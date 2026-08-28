namespace RocketAgent.Core;

/// <summary>
/// A request that came back unsuccessful, with the three things the reaction depends on:
/// the status, the <c>errorType</c> that separates "no rights" from "no such message"
/// (SPEC §7, §12.11), and the two rate-limit headers (SPEC §5, §12.9). No header value that
/// could carry the token is kept here.
/// </summary>
public sealed class RocketRequestFailed : Exception
{
    public RocketRequestFailed(
        int status,
        string? errorType = null,
        TimeSpan? retryAfter = null,
        DateTimeOffset? rateLimitReset = null)
        : base($"server refused the request: status {status}, errorType {errorType ?? "-"}")
    {
        Status = status;
        ErrorType = errorType;
        RetryAfter = retryAfter;
        RateLimitReset = rateLimitReset;
    }

    public int Status { get; }

    /// <summary>
    /// <c>errorType</c> from the response body — the only thing that tells a refusal of
    /// access apart from a plain bad request (SPEC §5, §12.11).
    /// </summary>
    public string? ErrorType { get; }

    /// <summary><c>Retry-After</c>, when the server sent it (SPEC §5).</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary><c>X-Ratelimit-Reset</c> parsed from milliseconds (SPEC §5, §12.17).</summary>
    public DateTimeOffset? RateLimitReset { get; }
}
