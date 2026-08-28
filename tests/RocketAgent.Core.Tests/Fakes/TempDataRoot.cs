using Microsoft.Data.Sqlite;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// A throwaway stand-in for <c>%APPDATA%\Igor Zviagintsev\Rocket Agent</c> — the layout of SPEC
/// §2 under <see cref="Path.GetTempPath"/>. The real roaming folder is never read and never
/// written: the root is created here and deleted here.
/// </summary>
internal sealed class TempDataRoot : IDisposable
{
    public TempDataRoot() =>
        Root = Path.Combine(Path.GetTempPath(), "rocket-agent-tests", Guid.NewGuid().ToString("n"));

    /// <summary>What <c>%APPDATA%</c> stands in as — nothing under it exists until it is made.</summary>
    public string Root { get; }

    public string DatabasePath => CachePaths.DatabaseFile(Root);

    public string LogPath => CachePaths.LogFile(Root);

    public bool DatabaseExists => File.Exists(DatabasePath);

    /// <summary>Reads the database the way a second process would — a connection of its own.</summary>
    public string? Scalar(string sql)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWrite,
            }.ToString());

        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp folder is noise, not a test failure.
        }
    }
}
