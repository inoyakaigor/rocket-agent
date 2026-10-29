namespace RocketAgent.Core;

/// <summary>
/// The address of one message in the Rocket.Chat web client (docs/bugs/35).
///
/// Built out of the cache and nothing else — no request is made and none is needed: the room
/// kind decides the segment, the room's <c>name</c> is the segment after it, and the message id
/// goes in the query. Measured on the live cache, all three kinds carry what is wanted:
///
/// <code>
/// c  name='Serbia'          -> /channel/Serbia?msg=…
/// p  name='FT-25_CRM_team'  -> /group/FT-25_CRM_team?msg=…
/// d  name='o.popov'         -> /direct/o.popov?msg=…
/// </code>
///
/// It is <c>name</c> and never <c>fname</c>: a private group can have a generated name and a
/// human title beside it — measured, <c>name='dwkZ4oNwsAdrBcHqH'</c> with
/// <c>fname='BF-10716 … Keycloak …'</c> — and only the first one is a path. For a direct room
/// the name is the other person's username, which is what that path wants.
///
/// <para>A reply inside a thread gets <c>/thread/&lt;tmid&gt;</c> before the query
/// (docs/bugs/40). Without it the address names the main timeline of the room, and a thread
/// reply is not in the main timeline — the client opens the room and shows nothing, which is a
/// link that looks right and does not work. Measured 29 October: four of eight rows of one
/// <c>list_runs</c> table pointed at messages with a <c>tmid</c>.</para>
///
/// <code>
/// c  thread reply -> /channel/p2_all/thread/wrZbWZbiTTHrieLxb?msg=mWzv5NuLKqiZH2jqL
/// </code>
///
/// <para>Both halves are the server's own shape, counted on the live cache: 30 448 permalinks
/// written by Rocket.Chat itself, 29 955 of them <c>?msg=</c> and 493 <c>/thread/</c>, and the
/// two combined where a thread reply is meant.</para>
/// </summary>
public static class MessageLink
{
    /// <summary>
    /// The link, or <see langword="null"/> when the cache cannot say where the message lives —
    /// a room it never downloaded, or one with no name. Null rather than a guessed address: a
    /// link that opens the wrong room is worse than a row without one, because it is acted on.
    /// </summary>
    /// <param name="tmid">
    /// The thread the message is a reply in, or <see langword="null"/> for one that sits in the
    /// room itself. A thread root has no <c>tmid</c> of its own and wants none: it is in the
    /// main timeline, which is where <c>?msg=</c> alone lands.
    /// </param>
    public static string? For(Uri? server, Room? room, string? messageId, string? tmid = null)
    {
        if (server is null || room is null || string.IsNullOrEmpty(room.Name) || string.IsNullOrEmpty(messageId))
        {
            return null;
        }

        var thread = string.IsNullOrEmpty(tmid)
            ? string.Empty
            : $"/thread/{Uri.EscapeDataString(tmid)}";

        // AbsoluteUri and not ToString: ToString hands back the unescaped form, so a room name
        // with a space in it would come out as a link that breaks at the space.
        return new Uri(
                server,
                $"{Segment(room.Kind)}/{Uri.EscapeDataString(room.Name)}{thread}"
                + $"?msg={Uri.EscapeDataString(messageId)}")
            .AbsoluteUri;
    }

    /// <summary>
    /// What the web client calls each kind of room in a path. The three of SPEC §4 and no
    /// fourth — an unknown kind would be a path invented for a room we do not have.
    /// </summary>
    private static string Segment(RoomKind kind) => kind switch
    {
        RoomKind.Channel => "channel",
        RoomKind.PrivateGroup => "group",
        RoomKind.Direct => "direct",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "no web path for this room kind"),
    };
}
