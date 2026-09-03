namespace RocketAgent.Core;

/// <summary>
/// The endpoint allowlist of SPEC §5 — and nothing besides it. Only HTTP, only GET.
/// </summary>
public static class RocketEndpoints
{
    public const string Me = "/api/v1/me";
    public const string TeamsList = "/api/v1/teams.list";
    public const string RoomsGet = "/api/v1/rooms.get";
    public const string SubscriptionsGet = "/api/v1/subscriptions.get";
    public const string SyncMessages = "/api/v1/chat.syncMessages";
    public const string ImHistory = "/api/v1/im.history";
    public const string ChannelsHistory = "/api/v1/channels.history";
    public const string GroupsHistory = "/api/v1/groups.history";
    public const string GetMessage = "/api/v1/chat.getMessage";

    /// <summary>Attachment download path (SPEC §8, §12.6): <c>/file-upload/&lt;fileId&gt;/&lt;name&gt;</c>.</summary>
    public const string FileUploadPrefix = "/file-upload/";

    /// <summary>Every path the client is allowed to request, verbatim from the SPEC §5 table.</summary>
    public static IReadOnlyList<string> Allowlist { get; } =
    [
        Me,
        TeamsList,
        RoomsGet,
        SubscriptionsGet,
        SyncMessages,
        ImHistory,
        ChannelsHistory,
        GroupsHistory,
        GetMessage,
    ];

    /// <summary>Path a request may take only because it is an attachment download.</summary>
    public static bool IsAllowed(string absolutePath) =>
        Allowlist.Contains(absolutePath) || absolutePath.StartsWith(FileUploadPrefix, StringComparison.Ordinal);

    /// <summary>
    /// The history endpoint of a room kind. Used only for the backwards walk (SPEC §5, §6).
    /// </summary>
    public static string HistoryFor(RoomKind kind) => kind switch
    {
        RoomKind.Direct => ImHistory,
        RoomKind.Channel => ChannelsHistory,
        RoomKind.PrivateGroup => GroupsHistory,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "no history endpoint for this room kind"),
    };
}
