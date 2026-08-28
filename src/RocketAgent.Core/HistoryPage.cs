namespace RocketAgent.Core;

/// <summary>
/// One page of <c>*.history</c>. Sorted newest to oldest; the response carries only
/// <c>messages</c> and <c>success</c> — there is no <c>total</c> and no next-page flag,
/// so a short page is the single available end-of-history signal (SPEC §12.2, §12.3).
/// </summary>
public sealed record HistoryPage
{
    public required IReadOnlyList<ServerMessage> Messages { get; init; }
}
