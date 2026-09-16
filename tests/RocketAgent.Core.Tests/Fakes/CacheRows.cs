namespace RocketAgent.Core.Tests.Fakes;

/// <summary>Rows the SQLite tests write, so each test only spells out what it is about.</summary>
internal static class CacheRows
{
    public const string RoomId = "room-crm-frontend";

    public const string MessageId = "msg-abc123";

    /// <summary>SPEC §12.19's measured moment, the instant the fixtures hang on.</summary>
    public static readonly DateTimeOffset Ts = new(2026, 8, 15, 16, 8, 12, 933, TimeSpan.Zero);

    public static Room Room(
        string? id = null,
        RoomKind kind = RoomKind.PrivateGroup,
        DateTimeOffset? syncedFrom = null,
        long syncedUpdatesMs = 1_755_274_092_933,
        long syncedDeletesMs = 1_755_100_000_111,
        RoomDepth depth = RoomDepth.Full,
        RoomAttention attention = RoomAttention.Mentions,
        bool backfillDone = false,
        bool accessible = true) => new()
        {
            Id = id ?? RoomId,
            Kind = kind,

            // SPEC §4, §12.18: the slug and the name a human sees diverge, and both are stored.
            Name = "rsFvkNbHZwKALX4xK",
            Fname = "CRM-Frontend",
            ServerUpdatedAt = Ts.AddSeconds(72),
            SyncedFrom = syncedFrom,
            SyncedUpdatesMs = syncedUpdatesMs,
            SyncedDeletesMs = syncedDeletesMs,
            CheckedAt = Ts.AddSeconds(72),
            Depth = depth,
            Attention = attention,
            BackfillDone = backfillDone,
            Accessible = accessible,
        };

    public static CachedMessage Message(
        string? id = null,
        string? roomId = null,
        DateTimeOffset? ts = null,
        DateTimeOffset? updatedAt = null,
        string? text = "Отчёт за июль готов",
        string? tmid = null,
        string? raw = null,
        string? author = null,
        MentionsMeState mentionsMe = MentionsMeState.None) => new()
        {
            Id = id ?? MessageId,
            RoomId = roomId ?? RoomId,
            Tmid = tmid,
            Author = author ?? "i.zviagintsev",
            Ts = ts ?? Ts,
            UpdatedAt = updatedAt ?? ts ?? Ts,
            Text = text,
            MentionsMe = mentionsMe,
            Raw = raw ?? """{"_id":"msg-abc123","msg":"Отчёт за июль готов"}""",
        };
}
