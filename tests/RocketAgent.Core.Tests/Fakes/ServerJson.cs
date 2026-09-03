using System.Globalization;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// Response fixtures shaped exactly as measured against workzone.chat (SPEC §12).
/// Nothing here is invented: <c>*.history</c> carries only <c>messages</c> and
/// <c>success</c>; the cursor delta carries <c>result.updated</c>,
/// <c>result.deleted</c> and <c>result.cursor</c> with millisecond strings;
/// <c>result.deleted[]</c> carries nothing but <c>_id</c> and <c>_deletedAt</c>.
/// </summary>
internal static class ServerJson
{
    private const string Format = "yyyy-MM-ddTHH:mm:ss.fffZ";

    public static string Iso(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    public static string Ms(DateTimeOffset value) =>
        value.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    public static string Message(
        string id,
        string roomId,
        DateTimeOffset ts,
        DateTimeOffset? updatedAt = null,
        string author = "a.petrov",
        string text = "тело сообщения",
        string? tmid = null,
        IEnumerable<string>? mentions = null,
        IEnumerable<string>? replies = null,
        string authorId = "usr-petrov",
        IEnumerable<string>? attachments = null)
    {
        var updated = updatedAt ?? ts;
        var thread = tmid is null ? string.Empty : $"\"tmid\":\"{tmid}\",";

        // SPEC §12.20: a thread root carries replies[] with the list of participants — that is
        // the field "my thread" is read off, without looking for the author of the root.
        var participants = replies is null
            ? string.Empty
            : $"\"replies\":[{string.Join(",", replies.Select(userId => $"\"{userId}\""))}],";

        // SPEC §4, §8: an attachment travels in attachments[] and nowhere else, so a message
        // without one carries no such array at all.
        var files = attachments is null
            ? string.Empty
            : $"\"attachments\":[{string.Join(",", attachments)}],";

        return $$"""
            {"_id":"{{id}}","rid":"{{roomId}}","ts":"{{Iso(ts)}}","_updatedAt":"{{Iso(updated)}}",{{thread}}{{participants}}{{files}}"msg":"{{text}}","u":{"_id":"{{authorId}}","username":"{{author}}"},"mentions":[{{string.Join(",", mentions ?? [])}}],"channels":[]}
            """;
    }

    /// <summary>
    /// A message that quotes another one. SPEC §7: the text of the quoted message travels
    /// inside the quoting message's <c>attachments[]</c> with a <c>message_link</c>, and that is
    /// the whole reason a link into an inaccessible room is readable at all.
    /// </summary>
    public static string QuotingMessage(
        string id,
        string roomId,
        DateTimeOffset ts,
        string quotedId,
        string quotedRoomName,
        DateTimeOffset quotedTs,
        string quotedAuthor = "k.orlova",
        string quotedText = "исходное сообщение",
        string author = "a.petrov",
        string text = "смотри выше")
    {
        var link = $"https://workzone.chat/channel/{quotedRoomName}?msg={quotedId}";
        var attachment =
            $$"""{"text":"{{quotedText}}","author_name":"{{quotedAuthor}}","author_icon":"/avatar/{{quotedAuthor}}","ts":"{{Iso(quotedTs)}}","message_link":"{{link}}"}""";

        return $$"""
            {"_id":"{{id}}","rid":"{{roomId}}","ts":"{{Iso(ts)}}","_updatedAt":"{{Iso(ts)}}","msg":"{{text}}","u":{"_id":"usr-petrov","username":"{{author}}"},"attachments":[{{attachment}}],"mentions":[],"channels":[]}
            """;
    }

    /// <summary>
    /// One element of <c>attachments[]</c> for a file, in the shape measured in §12.6: the id and
    /// the name live in the link, <c>/file-upload/&lt;fileId&gt;/&lt;name&gt;</c>, with the name
    /// URL-encoded — which is why a name with a space, a comma or Cyrillic in it is a fixture
    /// worth having and not an exotic case.
    /// </summary>
    public static string Attachment(
        string fileId,
        string name,
        string mime = "image/png",
        long size = 458_752)
    {
        var link = $"/file-upload/{fileId}/{Uri.EscapeDataString(name)}";

        return $$"""
            {"title":"{{name}}","title_link":"{{link}}","title_link_download":true,"image_url":"{{link}}","image_type":"{{mime}}","image_size":{{size}},"type":"file"}
            """;
    }

    /// <summary>A <c>chat.getMessage</c> answer: one message under <c>message</c>.</summary>
    public static string OneMessage(string message) =>
        $$"""{"message":{{message}},"success":true}""";

    /// <summary>
    /// One entry of <c>mentions[]</c> for a person. No <c>type</c> field: that is what tells a
    /// human apart from a team (SPEC §12.20).
    /// </summary>
    public static string PersonMention(string userId, string username = "i.zviagintsev") =>
        $$"""{"_id":"{{userId}}","username":"{{username}}","name":"Иван Звягинцев"}""";

    /// <summary>
    /// One entry of <c>mentions[]</c> for <c>@all</c> or <c>@here</c> (SPEC §9). The same shape a
    /// human mention has — no <c>type</c> — and the <c>_id</c> is the word itself rather than a
    /// user id, which is the only thing that tells the two apart.
    /// </summary>
    public static string EveryoneMention(string word) =>
        $$"""{"_id":"{{word}}","username":"{{word}}"}""";

    /// <summary>
    /// One entry of <c>mentions[]</c> for a team, in the shape measured live in
    /// <c>ENV_STAGING</c>: <c>{ name, type: "team", _id }</c> (SPEC §12.20). The <c>_id</c> is
    /// the team's own, not its room's (SPEC §12.21).
    /// </summary>
    public static string TeamMention(string teamId, string name) =>
        $$"""{"name":"{{name}}","type":"team","_id":"{{teamId}}"}""";

    /// <summary>
    /// One element of <c>teams.list</c>'s <c>teams[]</c>. Both ids are present because they are
    /// different values and the mark is decided by exactly one of them (SPEC §12.21).
    /// </summary>
    public static string Team(string id, string roomId, string name) =>
        $$"""{"_id":"{{id}}","name":"{{name}}","type":0,"roomId":"{{roomId}}"}""";

    /// <summary>
    /// A <c>teams.list</c> answer: the envelope of the published schema, all teams in one page,
    /// which is what <c>count=0</c> asks for (SPEC §5, §12.21).
    /// </summary>
    public static string TeamsList(params string[] teams) =>
        $$"""{"teams":[{{string.Join(",", teams)}}],"total":{{teams.Length}},"count":{{teams.Length}},"offset":0,"success":true}""";

    /// <summary>A <c>*.history</c> page: newest first, oldest last (SPEC §12.2).</summary>
    public static string HistoryPage(params string[] messages) =>
        $$"""{"messages":[{{string.Join(",", messages)}}],"success":true}""";

    /// <summary>
    /// A <c>*.history</c> page of <paramref name="count"/> messages, newest first, one
    /// minute apart, ids ascending in response order.
    /// </summary>
    public static string HistoryPage(string roomId, DateTimeOffset newest, int count, string idPrefix = "m")
    {
        var messages = Enumerable.Range(0, count)
            .Select(i => Message($"{idPrefix}{i:D3}", roomId, newest.AddMinutes(-i)))
            .ToArray();

        return HistoryPage(messages);
    }

    public static string Deleted(string id, DateTimeOffset deletedAt) =>
        $$"""{"_id":"{{id}}","_deletedAt":"{{Iso(deletedAt)}}"}""";

    public static string SyncPage(
        IEnumerable<string>? updated = null,
        IEnumerable<string>? deleted = null,
        DateTimeOffset? next = null,
        DateTimeOffset? previous = null)
    {
        var cursor =
            $$"""{"next":{{Quoted(next)}},"previous":{{Quoted(previous)}}}""";

        return $$"""
            {"result":{"updated":[{{string.Join(",", updated ?? [])}}],"deleted":[{{string.Join(",", deleted ?? [])}}],"cursor":{{cursor}}},"success":true}
            """;
    }

    public static string Room(
        string id,
        string kind,
        DateTimeOffset updatedAt,
        string? name = null,
        string? fname = null) =>
        $$"""
        {"_id":"{{id}}","t":"{{kind}}","name":"{{name ?? id}}","fname":"{{fname ?? name ?? id}}","_updatedAt":"{{Iso(updatedAt)}}","msgs":42}
        """;

    /// <summary>
    /// A direct message exactly as <c>rooms.get</c> hands one over (measured live): no
    /// <c>name</c>, no <c>fname</c>, and the pair of logins in <c>usernames</c> instead.
    /// </summary>
    public static string DirectRoom(string id, DateTimeOffset updatedAt) =>
        $$"""
        {"_id":"{{id}}","t":"d","usernames":["i.zviagintsev","i.chsherbakov"],"_updatedAt":"{{Iso(updatedAt)}}","msgs":42}
        """;

    /// <summary>
    /// One element of <c>subscriptions.get</c>'s <c>update[]</c>: <c>rid</c> points at the room,
    /// and the subscription has an <c>_id</c> of its own that nothing reads.
    /// </summary>
    public static string Subscription(
        string roomId,
        string kind,
        DateTimeOffset updatedAt,
        string? name = null,
        string? fname = null) =>
        $$"""
        {"_id":"sub-{{roomId}}","rid":"{{roomId}}","t":"{{kind}}","name":"{{name ?? roomId}}","fname":"{{fname ?? name ?? roomId}}","_updatedAt":"{{Iso(updatedAt)}}"}
        """;

    /// <summary>A <c>subscriptions.get</c> answer.</summary>
    public static string Subscriptions(params string[] subscriptions) =>
        $$"""{"update":[{{string.Join(",", subscriptions)}}],"remove":[],"success":true}""";

    /// <summary>
    /// An element of <c>remove[]</c>. The published schema types these as a bare object and
    /// there is no measurement of one, so nothing is put in beyond <c>_id</c> — the one field
    /// SPEC §4 needs out of that array.
    /// </summary>
    public static string Removed(string id) => $$"""{"_id":"{{id}}"}""";

    /// <summary>A <c>rooms.get</c> answer with nothing removed.</summary>
    public static string RoomsGet(params string[] rooms) => RoomsGet(rooms, []);

    /// <summary>Both arrays of <c>rooms.get</c>: what changed and what is gone (SPEC §4).</summary>
    public static string RoomsGet(IEnumerable<string> update, IEnumerable<string> removed) =>
        $$"""{"update":[{{string.Join(",", update)}}],"remove":[{{string.Join(",", removed)}}],"success":true}""";

    private static string Quoted(DateTimeOffset? value) =>
        value is null ? "null" : $"\"{Ms(value.Value)}\"";
}
