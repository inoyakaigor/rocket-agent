namespace RocketAgent.Core;

/// <summary>Access to the <c>agent_runs</c> table (SPEC §4).</summary>
public interface IRunStore
{
    /// <summary>
    /// Inserts the row and hands back the same run with the id the table assigned. The
    /// <see cref="AgentRun.Id"/> of the argument is ignored — the column is
    /// <c>INTEGER PRIMARY KEY AUTOINCREMENT</c> (SPEC §4).
    /// </summary>
    AgentRun Add(AgentRun run);

    /// <summary>Writes an existing row back — a status change and its <c>finished_at</c>.</summary>
    void Save(AgentRun run);

    AgentRun? Find(long id);

    /// <summary>Every row, oldest first by <c>started_at</c>.</summary>
    IReadOnlyList<AgentRun> All();
}
