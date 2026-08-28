using Microsoft.Data.Sqlite;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// A throwaway database file under <see cref="Path.GetTempPath"/>, with a raw connection for
/// looking at the schema the way a second process would. A file and not <c>:memory:</c> on
/// purpose: schema ownership, WAL and a second writer do not exist on an in-memory database.
/// The real <c>%APPDATA%</c> is never involved — the folder is created here and deleted here.
/// </summary>
internal sealed class TempCacheFile : IDisposable
{
    public TempCacheFile()
    {
        Folder = Path.Combine(Path.GetTempPath(), "rocket-agent-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Folder);
        DatabasePath = Path.Combine(Folder, CachePaths.DatabaseFileName);
    }

    public string Folder { get; }

    public string DatabasePath { get; }

    public bool DatabaseExists => File.Exists(DatabasePath);

    /// <summary>A connection of its own on the same file — the stand-in for the other process.</summary>
    public SqliteConnection OpenRaw()
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWrite,
            }.ToString());

        connection.Open();
        return connection;
    }

    /// <summary>First column of the first row, as text; <c>null</c> when there is no row.</summary>
    public string? Scalar(string sql)
    {
        using var connection = OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value);
    }

    /// <summary>First column of every row, as text, in the order the query returned them.</summary>
    public IReadOnlyList<string> Column(string sql)
    {
        using var connection = OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;

        var values = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            values.Add(reader.IsDBNull(0) ? string.Empty : reader.GetValue(0).ToString() ?? string.Empty);
        }

        return values;
    }

    public void Execute(string sql)
    {
        using var connection = OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Column names of a table, in declaration order.</summary>
    public IReadOnlyList<string> Columns(string table) =>
        Column($"SELECT name FROM pragma_table_info('{table}') ORDER BY cid");

    public void Dispose()
    {
        // Pooled connections keep the file handle open, and Windows will not delete it then.
        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder is noise, not a test failure.
        }
    }
}
