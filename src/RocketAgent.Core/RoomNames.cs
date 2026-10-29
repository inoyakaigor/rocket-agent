namespace RocketAgent.Core;

/// <summary>
/// The two names of every room, kept in step through <c>subscriptions.get</c> (SPEC §4, §5, §9).
///
/// <c>rooms.get</c> is the source of what changed; it is not the source of what a room is
/// called. On a direct message it returns no <c>name</c> and no <c>fname</c> at all, so a
/// personal chat would sit in the cache under its room id — and the agent could not answer
/// "what did Popov write", which is the whole point of having the room in the list.
///
/// The watermark lives in the instance and not in a column, for the same reason the refusal
/// count does (SPEC §4): it is only needed between two ticks. A restart asks once without
/// <c>updatedSince</c> and gets every subscription back — one heavier answer at start, against
/// a schema change that would have to be migrated forever.
/// </summary>
public sealed class RoomNames
{
    private readonly IRocketServer _server;
    private readonly IRoomStore _rooms;
    private readonly Dictionary<string, SubscriptionInfo> _known = new(StringComparer.Ordinal);
    private DateTimeOffset? _watermark;

    public RoomNames(IRocketServer server, IRoomStore rooms)
    {
        _server = server;
        _rooms = rooms;
    }

    /// <summary>
    /// One <c>subscriptions.get</c> per tick, asked as a delta, and the names it brings are
    /// written straight into the rooms it knows.
    ///
    /// Writing here and not only in <see cref="Named"/> is the whole of it. <c>rooms.get</c> is a
    /// delta too, so on a cache that is already full it hands back the two rooms that were busy
    /// this minute — a name applied only to what arrives there would reach those two and leave
    /// the rest under their identifiers for as long as they stay quiet. The subscription answer,
    /// by contrast, says who a room is regardless of whether anybody wrote in it.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        var subscriptions = await _server.GetSubscriptionsAsync(_watermark, cancellationToken);

        foreach (var subscription in subscriptions)
        {
            _known[subscription.RoomId] = subscription;

            if (_watermark is null || subscription.UpdatedAt > _watermark)
            {
                _watermark = subscription.UpdatedAt;
            }

            Rename(subscription);
        }
    }

    /// <summary>
    /// The stored room brought in line with its subscription. A row whose names are already right
    /// is left alone: a save per room per tick would rewrite the whole table once a minute, and
    /// on the first run after a restart — when the delta hands back every subscription there is —
    /// that is two hundred writes for nothing.
    /// </summary>
    private void Rename(SubscriptionInfo subscription)
    {
        if (_rooms.Find(subscription.RoomId) is not { } room)
        {
            return;
        }

        var name = subscription.Name ?? room.Name;
        var fname = subscription.Fname ?? room.Fname;

        // docs/bugs/41: and the kind, which was written once at first sight and never again. A
        // room converted from private to public kept the letter it was born with, and the link
        // built from it answered «Комната не найдена» — the one place a stale kind is visible,
        // and not the only place it is wrong.
        var kind = subscription.Kind ?? room.Kind;

        if (string.Equals(name, room.Name, StringComparison.Ordinal)
            && string.Equals(fname, room.Fname, StringComparison.Ordinal)
            && kind == room.Kind)
        {
            return;
        }

        _rooms.Save(room with { Name = name, Fname = fname, Kind = kind });
    }

    /// <summary>
    /// The same room with both names filled in where a subscription knows them. A room no
    /// subscription has spoken about is handed back untouched: the two endpoints are not rivals,
    /// and overwriting a channel's name with nothing would be worse than the name we have.
    /// </summary>
    public RoomInfo Named(RoomInfo info) =>
        _known.TryGetValue(info.Id, out var subscription)
            ? info with
            {
                Name = subscription.Name ?? info.Name,
                Fname = subscription.Fname ?? info.Fname,
            }
            : info;
}
