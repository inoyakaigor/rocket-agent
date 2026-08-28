namespace RocketAgent.Core;

/// <summary>
/// The two independent delta chains of <c>chat.syncMessages</c> in cursor mode.
/// They share nothing but the room and each carries its own watermark (SPEC §4, §6).
/// </summary>
public enum SyncChain
{
    /// <summary><c>type=UPDATED</c> — created or edited messages.</summary>
    Updated,

    /// <summary><c>type=DELETED</c> — ids only, run no more often than <c>deletes_minutes</c>.</summary>
    Deleted,
}
