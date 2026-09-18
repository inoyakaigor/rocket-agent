namespace RocketAgent.Core;

/// <summary>Access to the <c>messages</c> table (SPEC §4).</summary>
public interface IMessageStore
{
    CachedMessage? Find(string messageId);

    /// <summary>All cached rows of a room, ordered oldest to newest.</summary>
    IReadOnlyList<CachedMessage> ForRoom(string roomId);

    void Upsert(CachedMessage message);

    /// <summary>
    /// Sets <c>deleted = 1</c>, keeping the text. Does nothing when the row is absent —
    /// <c>deleted[]</c> carries no text to build one from (SPEC §6).
    /// </summary>
    void MarkDeleted(string messageId);

    /// <summary>
    /// How many rows the room has cached. Its own member and not <c>ForRoom(id).Count</c>:
    /// <c>list_rooms</c> asks it for every room, and materialising the rows to count them would
    /// pull the whole cache into memory — 600 thousand messages over 188 rooms by the measurement
    /// of SPEC §12.10.
    /// </summary>
    int CountForRoom(string roomId);

    /// <summary>
    /// <c>MAX(ts)</c> of the room — the upper bound of guaranteed coverage, which is why no
    /// <c>synced_to</c> column exists (SPEC §4, §6, §11). <c>null</c> when nothing is cached.
    /// </summary>
    DateTimeOffset? MaxTs(string roomId);

    /// <summary>
    /// For every thread whose <b>newest</b> message is addressed to the user personally, that
    /// message — one row per <c>tmid</c>, oldest first (SPEC §9).
    ///
    /// Newest and not merely newest-personal, and that is the whole trick: it makes the row's own
    /// <c>ts</c> the moment the thread last moved, so the silence gate needs nothing else to
    /// measure, and a thread the user has already answered in drops out by itself — his own
    /// messages are never <c>Personal</c> (SPEC §9).
    ///
    /// Its own query rather than a filter over <see cref="ForRoom"/>: the gate runs every tick
    /// and has to look at every thread, and <c>ForRoom</c> over every room would materialise the
    /// whole cache once a minute — 600 thousand messages over 188 rooms by the measurement of
    /// SPEC §12.10. Threads answering this are counted in tens.
    /// </summary>
    IReadOnlyList<CachedMessage> LatestPersonalThreadReplies();

    /// <summary>
    /// The replies of one thread, oldest first, root not included (SPEC §4). Deleted rows stay:
    /// the mark of §6 is what a reader of the conversation needs to see.
    /// </summary>
    IReadOnlyList<CachedMessage> ForThread(string tmid);

    /// <summary>
    /// The cached message that quoted <paramref name="messageId"/> — the one whose
    /// <c>attachments[].message_link</c> names that id (SPEC §7, step 2). Searched over
    /// <c>raw</c> and not over a column of its own: on a personal volume a scan is cheaper than
    /// another index per attachment. <c>null</c> when nobody quoted it.
    /// </summary>
    CachedMessage? FindQuoting(string messageId);

    /// <summary>
    /// Substring search over <c>messages.text</c>, case-insensitive including Cyrillic
    /// (SPEC §4, §11). No full-text index: <c>LIKE</c> over the personal volume is enough.
    ///
    /// Every filter is optional and any one alone is a question. An <paramref name="author"/>
    /// with no <paramref name="query"/> is «последние N сообщений этого человека», which is how
    /// a person asks about his own messages (docs/bugs/20) — <c>mentions_me</c> cannot stand in
    /// for that, because it marks what was addressed <b>to</b> the user and his own rows are
    /// always <see cref="MentionsMeState.None"/> (SPEC §9).
    ///
    /// <paramref name="mentions"/> is the other half of that: «упоминали ли меня здесь». It
    /// cannot be asked any other way, and the case that proved it was a mention of a team the
    /// user belongs to — the text then holds no name to search for at all (docs/bugs/21). It is
    /// a set of states, so that «помечено хоть как-нибудь» is one question and one answer rather
    /// than two calls the caller merges by hand; an empty list is no filter, the same as
    /// <c>null</c>.
    /// </summary>
    IReadOnlyList<CachedMessage> Search(
        string? query,
        string? roomId,
        string? author,
        IReadOnlyList<MentionsMeState>? mentions,
        int limit);
}
