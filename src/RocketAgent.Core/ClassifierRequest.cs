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

    public required IReadOnlyList<AgentCategory> Categories { get; init; }
}
