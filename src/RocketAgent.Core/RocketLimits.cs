namespace RocketAgent.Core;

/// <summary>Page sizes written literally into the request shapes of SPEC §6.</summary>
public static class RocketLimits
{
    /// <summary><c>count</c> on <c>*.history</c> — confirmed served in full (SPEC §6, §12.3).</summary>
    public const int HistoryPageCount = 200;

    /// <summary><c>count</c> on cursor-mode <c>chat.syncMessages</c> — honoured (SPEC §6, §12.15).</summary>
    public const int SyncPageCount = 200;

    /// <summary>
    /// <c>count</c> on <c>teams.list</c>: zero, which means "every team in one answer"
    /// (SPEC §5, §12.21). Ten teams need no paging, and paging a list read once an hour would
    /// only add a way for a team to go missing.
    /// </summary>
    public const int TeamsListCount = 0;
}
