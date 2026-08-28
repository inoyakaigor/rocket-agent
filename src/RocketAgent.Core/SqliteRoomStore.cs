using Microsoft.Data.Sqlite;

namespace RocketAgent.Core;

/// <summary>
/// The <c>rooms</c> table of SPEC §4. Timestamps are normalised to
/// <see cref="RocketTime.Format"/> on the way in, because every comparison over them is a
/// string comparison; <c>synced_updates_ms</c> and <c>synced_deletes_ms</c> are the exception
/// and stay whole integers.
/// </summary>
public sealed class SqliteRoomStore : IRoomStore
{
    private const string Columns =
        "id, kind, name, fname, server_updated_at, synced_from, synced_updates_ms, "
        + "synced_deletes_ms, checked_at, depth, attention, backfill_done, accessible";

    private readonly SqliteConnection _connection;

    public SqliteRoomStore(SqliteConnection connection) => _connection = connection;

    public Room? Find(string roomId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM rooms WHERE id = @id";
        command.Parameters.AddWithValue("@id", roomId);

        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<Room> All()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM rooms";

        var rooms = new List<Room>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rooms.Add(Read(reader));
        }

        return rooms;
    }

    public void Save(Room room)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            $"""
            INSERT OR REPLACE INTO rooms ({Columns})
            VALUES (@id, @kind, @name, @fname, @serverUpdatedAt, @syncedFrom, @syncedUpdatesMs,
                    @syncedDeletesMs, @checkedAt, @depth, @attention, @backfillDone, @accessible)
            """;

        command.Parameters.AddWithValue("@id", room.Id);
        command.Parameters.AddWithValue("@kind", RoomKinds.ToRaw(room.Kind));
        command.Parameters.AddWithValue("@name", Value(room.Name));
        command.Parameters.AddWithValue("@fname", Value(room.Fname));

        // SPEC §4: everything the server sent is normalised here, since synced_from is compared
        // against ts as a string and an unnormalised value would break coverage silently.
        command.Parameters.AddWithValue("@serverUpdatedAt", Value(room.ServerUpdatedAt));
        command.Parameters.AddWithValue("@syncedFrom", Value(room.SyncedFrom));

        // SPEC §4: the one exception to the string format — the next/previous cursors accept
        // whole milliseconds and nothing else.
        command.Parameters.AddWithValue("@syncedUpdatesMs", room.SyncedUpdatesMs);
        command.Parameters.AddWithValue("@syncedDeletesMs", room.SyncedDeletesMs);
        command.Parameters.AddWithValue("@checkedAt", Value(room.CheckedAt));
        command.Parameters.AddWithValue("@depth", DepthToText(room.Depth));
        command.Parameters.AddWithValue("@attention", AttentionToText(room.Attention));
        command.Parameters.AddWithValue("@backfillDone", room.BackfillDone ? 1 : 0);
        command.Parameters.AddWithValue("@accessible", room.Accessible ? 1 : 0);

        command.ExecuteNonQuery();
    }

    private static Room Read(SqliteDataReader reader)
    {
        var rawKind = reader.GetString(1);
        if (!RoomKinds.TryParse(rawKind, out var kind))
        {
            // SPEC §9: a room with an unknown t is never written, so meeting one on the way out
            // means the file was edited by something other than this client.
            throw new InvalidOperationException($"room '{reader.GetString(0)}' has an unknown kind '{rawKind}'");
        }

        return new Room
        {
            Id = reader.GetString(0),
            Kind = kind,
            Name = Text(reader, 2),
            Fname = Text(reader, 3),
            ServerUpdatedAt = Time(reader, 4),
            SyncedFrom = Time(reader, 5),
            SyncedUpdatesMs = reader.IsDBNull(6) ? 0 : reader.GetInt64(6),
            SyncedDeletesMs = reader.IsDBNull(7) ? 0 : reader.GetInt64(7),
            CheckedAt = Time(reader, 8),
            Depth = DepthFromText(reader.GetString(9)),
            Attention = AttentionFromText(reader.GetString(10)),
            BackfillDone = reader.GetInt64(11) != 0,
            Accessible = reader.GetInt64(12) != 0,
        };
    }

    private static object Value(string? text) => text ?? (object)DBNull.Value;

    private static object Value(DateTimeOffset? value) =>
        value is null ? DBNull.Value : RocketTime.ToIso(value.Value);

    private static string? Text(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetString(index);

    private static DateTimeOffset? Time(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : RocketTime.ParseIso(reader.GetString(index));

    private static string DepthToText(RoomDepth depth) => depth switch
    {
        RoomDepth.Unset => "unset",
        RoomDepth.None => "none",
        RoomDepth.Recent => "recent",
        RoomDepth.Full => "full",
        _ => throw new ArgumentOutOfRangeException(nameof(depth), depth, "unknown depth"),
    };

    private static RoomDepth DepthFromText(string text) => text switch
    {
        "unset" => RoomDepth.Unset,
        "none" => RoomDepth.None,
        "recent" => RoomDepth.Recent,
        "full" => RoomDepth.Full,
        _ => throw new InvalidOperationException($"unknown depth '{text}' in rooms"),
    };

    private static string AttentionToText(RoomAttention attention) => attention switch
    {
        RoomAttention.Ignore => "ignore",
        RoomAttention.Mentions => "mentions",
        RoomAttention.Digest => "digest",
        _ => throw new ArgumentOutOfRangeException(nameof(attention), attention, "unknown attention"),
    };

    private static RoomAttention AttentionFromText(string text) => text switch
    {
        "ignore" => RoomAttention.Ignore,
        "mentions" => RoomAttention.Mentions,
        "digest" => RoomAttention.Digest,
        _ => throw new InvalidOperationException($"unknown attention '{text}' in rooms"),
    };
}
