namespace RocketAgent.Core;

/// <summary>
/// <c>chat.getMessage</c> answered 400 (SPEC §7, §12.11). A missing room and a made-up id give
/// the same status, so the refusal names both possibilities and guesses at neither.
/// </summary>
public sealed class MessageUnavailableException : InvalidOperationException
{
    /// <summary>The wording of SPEC §7, step 4 — both cases, no guess between them.</summary>
    public const string Explanation =
        "message is unavailable: either there is no access to its room, or it does not exist";

    public MessageUnavailableException(string messageId)
        : base($"{Explanation} (id {messageId})") => MessageId = messageId;

    public string MessageId { get; }
}
