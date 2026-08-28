using Microsoft.Data.Sqlite;

namespace RocketAgent.Core;

/// <summary>
/// The <c>files</c> table of SPEC §4. Registration and the two download marks are separate
/// statements on purpose (SPEC §8): the delta cannot tell a new message from an edited one, so a
/// message coming back edited re-registers its attachments — and that must not un-download a
/// file that is already on disk.
/// </summary>
public sealed class SqliteFileStore : IFileStore
{
    private const string Columns =
        "file_id, message_id, room_id, name, mime, size, local_path, downloaded_at";

    private readonly SqliteConnection _connection;

    public SqliteFileStore(SqliteConnection connection) => _connection = connection;

    public CachedFile? Find(string fileId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM files WHERE file_id = @fileId";
        command.Parameters.AddWithValue("@fileId", fileId);

        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>
    /// Ordered by <c>rowid</c> and not by a column: SPEC §8 asks for the attachments of a message
    /// in the order they were declared, and insertion order is the only record of that — the
    /// table has no ordinal of its own (SPEC §4).
    /// </summary>
    public IReadOnlyList<CachedFile> ForMessage(string messageId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM files WHERE message_id = @messageId ORDER BY rowid";
        command.Parameters.AddWithValue("@messageId", messageId);

        var files = new List<CachedFile>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            files.Add(Read(reader));
        }

        return files;
    }

    public void Register(CachedFile file)
    {
        using var command = _connection.CreateCommand();

        // SPEC §8: local_path and downloaded_at are not among the columns the conflict branch
        // rewrites. They are written only by MarkDownloaded, after the bytes are on disk, so a
        // re-registration cannot claim a file is gone that is sitting right there.
        command.CommandText =
            """
            INSERT INTO files (file_id, message_id, room_id, name, mime, size)
            VALUES (@fileId, @messageId, @roomId, @name, @mime, @size)
            ON CONFLICT(file_id) DO UPDATE SET
                message_id = excluded.message_id,
                room_id    = excluded.room_id,
                name       = excluded.name,
                mime       = excluded.mime,
                size       = excluded.size
            """;

        command.Parameters.AddWithValue("@fileId", file.FileId);
        command.Parameters.AddWithValue("@messageId", file.MessageId);
        command.Parameters.AddWithValue("@roomId", file.RoomId);

        // SPEC §8: the name is stored as the server sent it — the sanitising happens on the way
        // to disk, and local_path is what says where the file actually landed.
        command.Parameters.AddWithValue("@name", file.Name);
        command.Parameters.AddWithValue("@mime", file.Mime ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@size", file.Size ?? (object)DBNull.Value);

        command.ExecuteNonQuery();
    }

    public void MarkDownloaded(string fileId, string localPath, DateTimeOffset downloadedAt)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            """
            UPDATE files
               SET local_path = @localPath, downloaded_at = @downloadedAt
             WHERE file_id = @fileId
            """;

        command.Parameters.AddWithValue("@fileId", fileId);
        command.Parameters.AddWithValue("@localPath", localPath);

        // SPEC §4: one format for every time field, UTC.
        command.Parameters.AddWithValue("@downloadedAt", RocketTime.ToIso(downloadedAt));

        command.ExecuteNonQuery();
    }

    private static CachedFile Read(SqliteDataReader reader) => new()
    {
        FileId = reader.GetString(0),
        MessageId = reader.GetString(1),
        RoomId = reader.GetString(2),
        Name = reader.GetString(3),
        Mime = reader.IsDBNull(4) ? null : reader.GetString(4),
        Size = reader.IsDBNull(5) ? null : reader.GetInt64(5),

        // NULL = not downloaded yet (SPEC §4), and the pair is written and read together.
        LocalPath = reader.IsDBNull(6) ? null : reader.GetString(6),
        DownloadedAt = reader.IsDBNull(7) ? null : RocketTime.ParseIso(reader.GetString(7)),
    };
}
