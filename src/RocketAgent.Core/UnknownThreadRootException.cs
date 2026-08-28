namespace RocketAgent.Core;

/// <summary>
/// <c>get_thread</c> named a root that is not in the cache (SPEC §6, §11). The room of a thread
/// is derived from its root, so with no root there is no room to check the freshness of and no
/// tail to catch up — the honest answer is a refusal, because an empty transcript would read as
/// "the thread has no replies" rather than as "we never downloaded its root".
/// </summary>
public sealed class UnknownThreadRootException : InvalidOperationException
{
    public UnknownThreadRootException(string tmid)
        : base($"thread root '{tmid}' is not in the cache, so the thread cannot be read")
        => Tmid = tmid;

    public string Tmid { get; }
}
