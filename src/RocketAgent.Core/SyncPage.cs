namespace RocketAgent.Core;

/// <summary>
/// One page of cursor-mode <c>chat.syncMessages</c>: <c>result.updated</c>,
/// <c>result.deleted</c> and <c>result.cursor</c> with <c>next</c>/<c>previous</c>
/// as millisecond strings (SPEC §12.15).
/// </summary>
public sealed record SyncPage
{
    public required IReadOnlyList<ServerMessage> Updated { get; init; }

    public required IReadOnlyList<DeletedMessageRef> Deleted { get; init; }

    /// <summary><c>cursor.next</c> parsed to whole milliseconds; <c>null</c> when the chain is exhausted.</summary>
    public long? NextMs { get; init; }

    /// <summary><c>cursor.previous</c> parsed to whole milliseconds.</summary>
    public long? PreviousMs { get; init; }
}
