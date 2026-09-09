using System.Net;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// What the fake network hands back: a status, a body, response headers, or nothing at all
/// when the transport itself fails. SPEC §5 splits refusal of access from refusal of service,
/// and telling them apart needs all three of status, <c>errorType</c> and headers.
/// </summary>
internal sealed record FakeReply
{
    public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

    public string Body { get; init; } = string.Empty;

    /// <summary>
    /// What the answer says it is. JSON for everything the API returns; an avatar answers png or
    /// jpeg, and the extension it lands under on disk follows this and not a guess (SPEC §2).
    /// </summary>
    public string ContentType { get; init; } = "application/json";

    public IReadOnlyList<(string Name, string Value)> Headers { get; init; } = [];

    /// <summary>
    /// Set when nothing comes back at all — a dropped connection or a timeout. The handler
    /// throws it instead of answering.
    /// </summary>
    public Exception? Transport { get; init; }

    public static FakeReply Ok(string body) => new() { Body = body };

    /// <summary>
    /// An unsuccessful answer shaped like Rocket.Chat's: <c>success: false</c> plus
    /// <c>errorType</c>, which is the only field that separates "no rights" from "no such
    /// message" (SPEC §7, §12.11).
    /// </summary>
    public static FakeReply Error(
        HttpStatusCode status,
        string? errorType = null,
        params (string Name, string Value)[] headers) => new()
        {
            Status = status,
            Body = errorType is null
                ? """{"success":false,"error":"refused"}"""
                : $$"""{"success":false,"error":"refused","errorType":"{{errorType}}"}""",
            Headers = headers,
        };

    /// <summary>SPEC §5: a network failure, in the same row of the table as <c>5xx</c>.</summary>
    public static FakeReply NetworkFailure() => new()
    {
        Transport = new HttpRequestException("connection reset by peer"),
    };

    /// <summary>SPEC §5: a timeout, in the same row of the table as <c>5xx</c>.</summary>
    public static FakeReply Timeout() => new()
    {
        Transport = new TaskCanceledException("the request timed out", new TimeoutException()),
    };
}
