namespace RocketAgent.Core;

/// <summary>
/// A rendered answer together with its truncation marks (SPEC §11). The client cuts the answer
/// itself, because the calling process has its own ceiling and would cut it silently outside
/// our code — so what was cut is stated in the text and carried as data for the MCP surface,
/// which reports the same marks without going through the text.
/// </summary>
public sealed record RenderedOutput
{
    public required string Text { get; init; }

    public required int ShownMessages { get; init; }

    /// <summary>How many messages the answer would have held without the ceiling.</summary>
    public required int TotalMessages { get; init; }

    /// <summary>
    /// Ids of the messages whose body was cut by <c>message_max_chars</c>, so each can be asked
    /// for separately and in full (SPEC §11).
    /// </summary>
    public required IReadOnlyList<string> TruncatedMessageIds { get; init; }
}
