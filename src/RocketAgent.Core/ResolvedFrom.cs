namespace RocketAgent.Core;

/// <summary>Which of the three steps of SPEC §7 produced the answer.</summary>
public enum ResolvedFrom
{
    /// <summary>Step 1 — the message itself was in the cache by <c>_id</c>.</summary>
    Cache,

    /// <summary>
    /// Step 2 — taken out of a quoting message's <c>attachments[].message_link</c>. This is what
    /// the official client shows, and it is data from a room we are in.
    /// </summary>
    Quote,

    /// <summary>Step 3 — one <c>chat.getMessage</c>.</summary>
    Server,
}
