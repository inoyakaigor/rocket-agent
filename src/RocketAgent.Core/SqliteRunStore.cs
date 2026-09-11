using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RocketAgent.Core;

/// <summary>
/// The <c>agent_runs</c> table of SPEC §4. Timestamps go in through
/// <see cref="RocketTime.Format"/> like everywhere else — <c>idx_runs_queued</c> orders on the
/// string, and one row written in another shape would sort into the wrong place silently.
/// </summary>
public sealed class SqliteRunStore : IRunStore
{
    /// <summary>Without <c>id</c>: the column is assigned by the table, never by the caller.</summary>
    private const string Writable =
        "subject_id, category, mode, status, report, queued_at, started_at, finished_at";

    private const string Columns = $"id, {Writable}";

    private readonly SqliteConnection _connection;

    public SqliteRunStore(SqliteConnection connection) => _connection = connection;

    public AgentRun Add(AgentRun run)
    {
        using var command = _connection.CreateCommand();

        // RETURNING rather than a second SELECT of last_insert_rowid(): the id belongs to this
        // statement, and reading it back on a connection two writers share would be a race
        // (SPEC §1).
        command.CommandText =
            $"""
            INSERT INTO agent_runs ({Writable})
            VALUES (@subjectId, @category, @mode, @status, @report, @queuedAt, @startedAt, @finishedAt)
            RETURNING id
            """;

        Bind(command, run);

        var id = command.ExecuteScalar()
            ?? throw new InvalidOperationException("agent_runs insert returned no id");

        return run with { Id = Convert.ToInt64(id, CultureInfo.InvariantCulture) };
    }

    public void Save(AgentRun run)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            """
            UPDATE agent_runs
               SET subject_id = @subjectId,
                   category = @category,
                   mode = @mode,
                   status = @status,
                   report = @report,
                   queued_at = @queuedAt,
                   started_at = @startedAt,
                   finished_at = @finishedAt
             WHERE id = @id
            """;

        command.Parameters.AddWithValue("@id", run.Id);
        Bind(command, run);
        command.ExecuteNonQuery();
    }

    public AgentRun? Find(long id)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM agent_runs WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>
    /// Oldest first, and <c>id</c> after <c>queued_at</c>: two runs queued inside the same tick
    /// share the instant to the millisecond, and without the tiebreak their order would be
    /// whatever the query planner felt like.
    /// </summary>
    public IReadOnlyList<AgentRun> All()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM agent_runs ORDER BY queued_at, id";

        var runs = new List<AgentRun>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            runs.Add(Read(reader));
        }

        return runs;
    }

    private static void Bind(SqliteCommand command, AgentRun run)
    {
        // SPEC §4, §10: the column is subject_id, because what it names depends on why the run
        // exists — the message of a personal run, the room of a digest one.
        command.Parameters.AddWithValue("@subjectId", run.SubjectId);
        command.Parameters.AddWithValue("@category", run.Category);

        // SPEC §4: mode is NULL for 'unclassified' — the one value that says the decision was
        // never made.
        command.Parameters.AddWithValue("@mode", (object?)run.Mode ?? DBNull.Value);
        command.Parameters.AddWithValue("@status", StatusToText(run.Status));
        command.Parameters.AddWithValue("@report", (object?)run.Report ?? DBNull.Value);
        command.Parameters.AddWithValue("@queuedAt", RocketTime.ToIso(run.QueuedAt));
        command.Parameters.AddWithValue(
            "@startedAt",
            run.StartedAt is null ? DBNull.Value : RocketTime.ToIso(run.StartedAt.Value));
        command.Parameters.AddWithValue(
            "@finishedAt",
            run.FinishedAt is null ? DBNull.Value : RocketTime.ToIso(run.FinishedAt.Value));
    }

    private static AgentRun Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        SubjectId = reader.GetString(1),
        Category = reader.GetString(2),
        Mode = reader.IsDBNull(3) ? null : reader.GetString(3),
        Status = StatusFromText(reader.GetString(4)),
        Report = reader.IsDBNull(5) ? null : reader.GetString(5),
        QueuedAt = RocketTime.ParseIso(reader.GetString(6)),
        StartedAt = reader.IsDBNull(7) ? null : RocketTime.ParseIso(reader.GetString(7)),
        FinishedAt = reader.IsDBNull(8) ? null : RocketTime.ParseIso(reader.GetString(8)),
    };

    /// <summary>
    /// SPEC §4: the five statuses as the schema spells them, through the one map both the
    /// storage and the surfaces read — a second copy here would be a second answer to what
    /// <c>waiting_user</c> means.
    /// </summary>
    private static string StatusToText(RunStatus status) => RunStatuses.ToRaw(status);

    private static RunStatus StatusFromText(string text) =>
        RunStatuses.TryParse(text, out var status)
            ? status
            : throw new InvalidOperationException($"unknown status '{text}' in agent_runs");
}
