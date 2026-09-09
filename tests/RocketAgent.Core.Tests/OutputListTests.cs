namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — lists are a table: <c>list_rooms</c> and <c>list_runs</c> have single-line
/// homogeneous records, so the field names go into the header once and the columns are aligned
/// with spaces. Repeating the names on every record, the way JSON does, would be pure overhead.
/// </summary>
public sealed class OutputListTests
{
    [Fact]
    public void RoomsTableNamesItsFieldsInTheHeaderOnlyOnce()
    {
        var text = OutputFormat.Rooms([Room("room-a", "CRM-Frontend"), Room("room-b", "ENV_STAGING")], Ceiling);

        Assert.Equal(1, Occurrences(text, "attention"));
    }

    [Fact]
    public void RoomsTablePutsTheHeaderOnTheFirstLine()
    {
        var text = OutputFormat.Rooms([Room("room-a", "CRM-Frontend")], Ceiling);

        Assert.Contains("attention", Lines(text)[0], StringComparison.Ordinal);
    }

    [Fact]
    public void RunsTableNamesItsFieldsInTheHeaderOnlyOnce()
    {
        var text = OutputFormat.Runs([Run(1, RunStatus.Done), Run(2, RunStatus.WaitingUser)], Ceiling);

        Assert.Equal(1, Occurrences(text, "status"));
    }

    [Fact]
    public void RunsTableSpendsOneLinePerRun()
    {
        var text = OutputFormat.Runs([Run(1, RunStatus.Done), Run(2, RunStatus.WaitingUser)], Ceiling);

        Assert.Equal(3, Lines(text).Length);
    }

    /// <summary>The defaults of SPEC §3 — these tests are about shape, not about the ceiling.</summary>
    private static readonly WatcherSettings Ceiling = new();

    private static RoomListEntry Room(string id, string name) => new()
    {
        RoomId = id,
        Name = id,
        Fname = name,
        Kind = RoomKind.PrivateGroup,
        Depth = RoomDepth.Recent,
        Attention = RoomAttention.Mentions,
        CoverageFrom = CacheRowsTs.AddDays(-30),
        CoverageTo = CacheRowsTs,
        CachedMessages = 412,
    };

    /// <summary>
    /// A line of <c>list_runs</c> as the renderer now takes it: the room, the author and the
    /// gist joined in, because a subject id told a reader nothing (SPEC §11).
    /// </summary>
    private static RunListEntry Run(long id, RunStatus status) => new()
    {
        Id = id,
        Subject = $"msg-{id}",
        Category = "action",
        Mode = "execute",
        Status = status,
        FinishedAt = CacheRowsTs.AddSeconds(41),
        Room = "CRM-Frontend",
        Author = "a.petrov",
        Gist = "надо сделать",
    };

    private static readonly DateTimeOffset CacheRowsTs = new(2026, 8, 15, 16, 8, 12, 933, TimeSpan.Zero);

    private static string[] Lines(string text) =>
        text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToArray();

    private static int Occurrences(string text, string token)
    {
        var count = 0;
        var at = text.IndexOf(token, StringComparison.Ordinal);
        while (at >= 0)
        {
            count++;
            at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal);
        }

        return count;
    }
}
