namespace RocketAgent.Core;

/// <summary>
/// The input of step 1 (SPEC §10): the message with its author and its <c>mentions_me</c> mark,
/// the room, the thread root when there is one, and the categories with their descriptions.
///
/// The command is part of the request rather than of the runner, so the one thing that tells the
/// two steps apart — which of the two <c>[agent]</c> commands is being started — is visible in
/// the call itself. There is no field here through which the classifier could act: acting outward
/// is the executor's alone, and that split is the whole permission control of SPEC §10.
/// </summary>
public sealed record ClassifierRequest
{
    /// <summary><c>[agent] classifier</c>, verbatim from the settings.</summary>
    public required string Command { get; init; }

    public required CachedMessage Message { get; init; }

    public required Room Room { get; init; }

    /// <summary><c>null</c> for a message that is not a thread reply (SPEC §10).</summary>
    public CachedMessage? ThreadRoot { get; init; }

    /// <summary>
    /// What was said before <see cref="Message"/> in the same exchange, oldest first, and empty
    /// when there is nothing to add (SPEC §9, §10).
    ///
    /// A personal room is a dialogue, so classifying its last line alone asks the wrong question:
    /// the twentieth reply of a conversation is «спасибо», and on its own that is neither a
    /// request nor a notice. The batch is what the silence of <c>dm_silence_minutes</c>
    /// delimited — see <see cref="AgentPipeline"/>.
    /// </summary>
    public IReadOnlyList<CachedMessage> Conversation { get; init; } = [];

    public required IReadOnlyList<AgentCategory> Categories { get; init; }
}
