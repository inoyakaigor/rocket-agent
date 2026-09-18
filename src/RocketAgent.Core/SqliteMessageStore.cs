using Microsoft.Data.Sqlite;

namespace RocketAgent.Core;

/// <summary>
/// The <c>messages</c> table of SPEC §4. An upsert from the delta rewrites
/// <c>text</c>, <c>updated_at</c>, <c>raw</c> and <c>mentions_me</c> and leaves <c>ts</c>
/// alone, so neither sorting nor coverage drift on an edit (SPEC §6). Search folds case
/// through the .NET function, never through SQLite's ASCII-only built-ins (SPEC §4).
/// </summary>
public sealed class SqliteMessageStore : IMessageStore
{
    private const string Columns =
        "id, room_id, tmid, author, ts, updated_at, text, mentions_me, deleted, raw";

    private readonly SqliteConnection _connection;

    public SqliteMessageStore(SqliteConnection connection) => _connection = connection;

    public CachedMessage? Find(string messageId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM messages WHERE id = @id";
        command.Parameters.AddWithValue("@id", messageId);

        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>SPEC §11: counted by the database, never by materialising the rows.</summary>
    public int CountForRoom(string roomId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM messages WHERE room_id = @roomId";
        command.Parameters.AddWithValue("@roomId", roomId);

        return Convert.ToInt32(command.ExecuteScalar());
    }

    public IReadOnlyList<CachedMessage> ForRoom(string roomId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM messages WHERE room_id = @roomId ORDER BY ts";
        command.Parameters.AddWithValue("@roomId", roomId);

        return ReadAll(command);
    }

    public void Upsert(CachedMessage message)
    {
        using var command = _connection.CreateCommand();

        // SPEC §6: the columns an edit rewrites are named outright — text, updated_at, raw,
        // mentions_me. ts is not among them, which is what keeps sorting and coverage from
        // drifting when the delta brings the same message back edited.
        command.CommandText =
            $"""
            INSERT INTO messages ({Columns})
            VALUES (@id, @roomId, @tmid, @author, @ts, @updatedAt, @text, @mentionsMe, @deleted, @raw)
            ON CONFLICT(id) DO UPDATE SET
                text        = excluded.text,
                updated_at  = excluded.updated_at,
                raw         = excluded.raw,
                mentions_me = excluded.mentions_me
            """;

        command.Parameters.AddWithValue("@id", message.Id);
        command.Parameters.AddWithValue("@roomId", message.RoomId);
        command.Parameters.AddWithValue("@tmid", message.Tmid ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@author", message.Author);

        // SPEC §4: one format for every time field, UTC, because ts BETWEEN, MIN(ts) and MAX(ts)
        // are all string comparisons.
        command.Parameters.AddWithValue("@ts", RocketTime.ToIso(message.Ts));
        command.Parameters.AddWithValue("@updatedAt", RocketTime.ToIso(message.UpdatedAt));
        command.Parameters.AddWithValue("@text", message.Text ?? (object)DBNull.Value);
        // SPEC §4, §9: the column carries the three states of the mark as the integers 0/1/2 —
        // the same INTEGER column, so nothing about the schema moves.
        command.Parameters.AddWithValue("@mentionsMe", (int)message.MentionsMe);
        command.Parameters.AddWithValue("@deleted", message.Deleted ? 1 : 0);
        command.Parameters.AddWithValue("@raw", message.Raw);

        command.ExecuteNonQuery();
    }

    /// <summary>
    /// SPEC §4, §6: a flag and never a row deletion, and never an insert either —
    /// <c>deleted[]</c> carries only <c>{ _id, _deletedAt }</c>, so a message that never reached
    /// the cache has no text to build a row from and the reference is dropped.
    /// </summary>
    public void MarkDeleted(string messageId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "UPDATE messages SET deleted = 1 WHERE id = @id";
        command.Parameters.AddWithValue("@id", messageId);
        command.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public IReadOnlyList<CachedMessage> ForThread(string tmid)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM messages WHERE tmid = @tmid ORDER BY ts";
        command.Parameters.AddWithValue("@tmid", tmid);

        return ReadAll(command);
    }

    /// <inheritdoc />
    public IReadOnlyList<CachedMessage> LatestPersonalThreadReplies()
    {
        using var command = _connection.CreateCommand();

        // `deleted` rows are out of both halves: SPEC §4 keeps the text of a deleted message, but
        // a conversation is not raised by something its author took back, and a deletion must not
        // count as the thread having moved either.
        command.CommandText =
            $"""
            SELECT {Columns} FROM messages
             WHERE tmid IS NOT NULL
               AND mentions_me = @personal
               AND deleted = 0
               AND ts = (SELECT MAX(peer.ts) FROM messages peer
                          WHERE peer.tmid = messages.tmid
                            AND peer.deleted = 0)
             ORDER BY ts
            """;

        command.Parameters.AddWithValue("@personal", (int)MentionsMeState.Personal);

        return ReadAll(command);
    }

    public DateTimeOffset? MaxTs(string roomId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT MAX(ts) FROM messages WHERE room_id = @roomId";
        command.Parameters.AddWithValue("@roomId", roomId);

        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : RocketTime.ParseIso((string)value);
    }

    /// <summary>
    /// SPEC §7, step 2: the quoting message is found through SQLite's JSON functions over
    /// <c>raw</c>, without a column of its own for the attachment.
    /// </summary>
    public CachedMessage? FindQuoting(string messageId)
    {
        using var command = _connection.CreateCommand();

        // The instr() prefilter is not an optimisation but a guard: json_type() raises on a raw
        // that is not JSON, and only rows already carrying the link are handed to it. The scan
        // itself is deliberate — on a personal volume it is cheaper than one more index per
        // attachment (SPEC §7).
        command.CommandText =
            $"""
            SELECT {Columns} FROM messages
            WHERE instr(raw, @marker) > 0
              AND json_valid(raw)
              AND json_type(raw, '$.attachments') = 'array'
              AND EXISTS (
                  SELECT 1 FROM json_each(raw, '$.attachments')
                  WHERE json_extract(value, '$.message_link') LIKE @link ESCAPE '\'
              )
            ORDER BY ts
            LIMIT 1
            """;

        var marker = $"msg={messageId}";
        command.Parameters.AddWithValue("@marker", marker);
        command.Parameters.AddWithValue("@link", $"%{EscapeLike(marker)}");

        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<CachedMessage> Search(
        string? query,
        string? roomId,
        string? author,
        IReadOnlyList<MentionsMeState>? mentions,
        int limit)
    {
        using var command = _connection.CreateCommand();

        // The states are an enum, so the list is built rather than parameterised as one value —
        // SQLite has no array parameter, and at most three numbers go in. Nothing from the
        // caller reaches the text: a word became a state on the surface or the call was refused.
        var marks = mentions is { Count: > 0 }
            ? $"mentions_me IN ({string.Join(", ", mentions.Select((_, at) => $"@mentions{at}"))})"
            : "1 = 1";

        // SPEC §4: the folding function does the work on both sides, so "Отчёт" is found by
        // "отчёт" — SQLite's own LIKE and lower() would only fold the ASCII half. Deleted rows
        // are deliberately not filtered out: they come back marked instead of vanishing, because
        // hiding them would answer "there was no such thing" about a message that existed and
        // whose text nobody else has any more.
        //
        // The author is folded on both sides too, and compared whole: a username is not a
        // substring question, and «сообщения i.zviagintsev» must not also answer with
        // i.zviagintsev.bot. Its NULL check comes before the text one so that an author alone is
        // a complete question — the newest N messages of that person (docs/bugs/20).
        command.CommandText =
            $"""
            SELECT {Columns} FROM messages
            WHERE (@roomId IS NULL OR room_id = @roomId)
              AND (@author IS NULL OR {CacheFunctions.FoldName}(author) = {CacheFunctions.FoldName}(@author))
              AND {marks}
              AND (@pattern IS NULL
                   OR (text IS NOT NULL AND {CacheFunctions.FoldName}(text) LIKE @pattern ESCAPE '\'))
            ORDER BY ts DESC
            LIMIT @limit
            """;

        command.Parameters.AddWithValue("@roomId", roomId ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@author", author ?? (object)DBNull.Value);

        // The column stores the number (SPEC §4), so the filter compares numbers; the word the
        // caller passed was turned into states on the surface.
        for (var at = 0; at < (mentions?.Count ?? 0); at++)
        {
            command.Parameters.AddWithValue($"@mentions{at}", (int)mentions![at]);
        }
        command.Parameters.AddWithValue(
            "@pattern",
            query is null ? DBNull.Value : $"%{EscapeLike(CacheFunctions.Fold(query))}%");
        command.Parameters.AddWithValue("@limit", limit);

        // Newest rows are the ones the limit keeps, and the answer is handed back oldest first.
        var newestFirst = ReadAll(command);
        newestFirst.Reverse();
        return newestFirst;
    }

    /// <summary>
    /// The query is a substring from a human, not a pattern: <c>%</c> and <c>_</c> in it have to
    /// match themselves rather than act as wildcards.
    /// </summary>
    private static string EscapeLike(string? value) =>
        (value ?? string.Empty)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static List<CachedMessage> ReadAll(SqliteCommand command)
    {
        var messages = new List<CachedMessage>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            messages.Add(Read(reader));
        }

        return messages;
    }

    private static CachedMessage Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        RoomId = reader.GetString(1),
        Tmid = reader.IsDBNull(2) ? null : reader.GetString(2),
        Author = reader.GetString(3),
        Ts = RocketTime.ParseIso(reader.GetString(4)),
        UpdatedAt = RocketTime.ParseIso(reader.GetString(5)),
        Text = reader.IsDBNull(6) ? null : reader.GetString(6),
        MentionsMe = (MentionsMeState)reader.GetInt64(7),
        Deleted = reader.GetInt64(8) != 0,
        Raw = reader.GetString(9),
    };
}
