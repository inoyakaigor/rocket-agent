namespace RocketAgent.Core;

/// <summary>
/// <c>get_thread</c> named a root that is not in the cache (SPEC §6, §11). The room of a thread
/// is derived from its root, so with no root there is no room to check the freshness of and no
/// tail to catch up — the honest answer is a refusal, because an empty transcript would read as
/// "the thread has no replies" rather than as "we never downloaded its root".
///
/// The refusal names the way out (docs/bugs/43). It is the whole of what the caller gets, and
/// the live session read it as "this room cannot be read" — it asked a human to mark the room
/// up and wait for the watcher, while one <c>get_history</c> would have opened the room from
/// the server and put the root in the cache on the way (docs/bugs/13).
/// </summary>
public sealed class UnknownThreadRootException : InvalidOperationException
{
    public UnknownThreadRootException(string tmid)
        : base($"thread root '{tmid}' is not in the cache, so the thread cannot be read; "
            + "read its room with get_history first — a room the cache has never seen is "
            + "opened from the server, and the root is in the cache afterwards")
        => Tmid = tmid;

    public string Tmid { get; }
}
