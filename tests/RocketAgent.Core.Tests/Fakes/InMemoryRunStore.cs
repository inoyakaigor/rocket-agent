namespace RocketAgent.Core.Tests.Fakes;

/// <summary>The <c>agent_runs</c> table without SQLite (SPEC §4).</summary>
internal sealed class InMemoryRunStore : IRunStore
{
    private readonly Dictionary<long, AgentRun> _runs = [];

    private long _lastId;

    /// <summary>
    /// The id is handed out here and not taken off the argument, exactly as
    /// <c>INTEGER PRIMARY KEY AUTOINCREMENT</c> does it (SPEC §4).
    /// </summary>
    public AgentRun Add(AgentRun run)
    {
        var stored = run with { Id = ++_lastId };
        _runs[stored.Id] = stored;
        return stored;
    }

    public void Save(AgentRun run) => _runs[run.Id] = run;

    public AgentRun? Find(long id) => _runs.TryGetValue(id, out var run) ? run : null;

    public IReadOnlyList<AgentRun> All() =>
        _runs.Values.OrderBy(r => r.StartedAt).ThenBy(r => r.Id).ToList();
}
