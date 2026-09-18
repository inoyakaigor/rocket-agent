using System.Text.Json;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>The <c>messages</c> table without SQLite.</summary>
internal sealed class InMemoryMessageStore : IMessageStore
{
    private readonly Dictionary<string, CachedMessage> _messages = new(StringComparer.Ordinal);

    public CachedMessage? Find(string messageId) =>
        _messages.TryGetValue(messageId, out var message) ? message : null;

    /// <summary>Counts how many times the rows themselves were asked for — see CountForRoom.</summary>
    public int ForRoomCalls { get; private set; }

    public IReadOnlyList<CachedMessage> ForRoom(string roomId)
    {
        ForRoomCalls++;
        return _messages.Values.Where(m => m.RoomId == roomId).OrderBy(m => m.Ts).ToList();
    }

    /// <summary>
    /// Counting must not go through <see cref="ForRoom"/>: on the real store that materialises
    /// every row (SPEC §11, §12.10). The call counter above is what pins that down in tests.
    /// </summary>
    public int CountForRoom(string roomId) => _messages.Values.Count(m => m.RoomId == roomId);

    public void Upsert(CachedMessage message) => _messages[message.Id] = message;

    public void MarkDeleted(string messageId)
    {
        if (_messages.TryGetValue(messageId, out var message))
        {
            _messages[messageId] = message with { Deleted = true };
        }
    }

    public DateTimeOffset? MaxTs(string roomId) =>
        _messages.Values.Where(m => m.RoomId == roomId).Max(m => (DateTimeOffset?)m.Ts);

    public IReadOnlyList<CachedMessage> ForThread(string tmid) =>
        _messages.Values
            .Where(m => string.Equals(m.Tmid, tmid, StringComparison.Ordinal))
            .OrderBy(m => m.Ts)
            .ToList();

    public IReadOnlyList<CachedMessage> LatestPersonalThreadReplies() =>
        _messages.Values
            .Where(m => m.Tmid is not null && !m.Deleted)
            .GroupBy(m => m.Tmid!, StringComparer.Ordinal)
            .Select(thread => thread.MaxBy(m => m.Ts)!)
            .Where(newest => newest.MentionsMe == MentionsMeState.Personal)
            .OrderBy(m => m.Ts)
            .ToList();

    /// <summary>
    /// SPEC §7, step 2 — the message whose <c>attachments[].message_link</c> names this id. The
    /// link is read out of <c>raw</c>, because that is the only place an attachment exists
    /// (SPEC §4).
    /// </summary>
    public CachedMessage? FindQuoting(string messageId) =>
        _messages.Values.OrderBy(m => m.Ts).FirstOrDefault(m => QuotesId(m, messageId));

    private static bool QuotesId(CachedMessage message, string messageId)
    {
        using var document = JsonDocument.Parse(message.Raw);
        if (!document.RootElement.TryGetProperty("attachments", out var attachments)
            || attachments.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return attachments.EnumerateArray().Any(attachment =>
            attachment.TryGetProperty("message_link", out var link)
            && link.ValueKind == JsonValueKind.String
            && link.GetString()!.EndsWith($"msg={messageId}", StringComparison.Ordinal));
    }

    /// <summary>
    /// The .NET comparison folds Cyrillic case on its own — that is exactly the property
    /// SQLite's built-ins lack and the reason SPEC §4 moves the folding out of SQL.
    /// </summary>
    public IReadOnlyList<CachedMessage> Search(
        string? query,
        string? roomId,
        string? author,
        IReadOnlyList<MentionsMeState>? mentions,
        int limit) =>
        _messages.Values
            .Where(m => roomId is null || m.RoomId == roomId)
            .Where(m => author is null
                || string.Equals(m.Author, author, StringComparison.InvariantCultureIgnoreCase))
            .Where(m => mentions is not { Count: > 0 } || mentions.Contains(m.MentionsMe))
            .Where(m => query is null
                || (m.Text is not null
                    && m.Text.Contains(query, StringComparison.InvariantCultureIgnoreCase)))
            .OrderBy(m => m.Ts)
            .TakeLast(limit)
            .ToList();
}
