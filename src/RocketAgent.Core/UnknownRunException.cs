namespace RocketAgent.Core;

/// <summary>
/// <c>get_run</c> named an id that <c>agent_runs</c> has no row for (SPEC §11). A refusal and
/// never an empty answer: an agent cannot tell "this run does not exist" from "the run finished
/// with nothing to say", and the second reading would send it off acting on a report nobody
/// wrote.
/// </summary>
public sealed class UnknownRunException : InvalidOperationException
{
    public UnknownRunException(long id)
        : base($"run '{id}' is unknown, agent_runs has no such row") => RunId = id;

    public long RunId { get; }
}
