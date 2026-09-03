using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — the table of <c>list_rooms</c> under the same two ceilings the transcript obeys.
/// Measured on the live cache: 195 rooms rendered 55819 characters against an
/// <c>output_max_chars</c> of 20000, uncut and unannounced — exactly the silent overflow §11
/// exists to prevent, and on the MCP surface it lands in an agent's context whole.
/// </summary>
public sealed class RoomTableTests
{
    /// <summary>One room in this workspace carries a whole task title as its fname.</summary>
    private const string LongName =
        "BF-8937 + BF-9774 [Tech] Реализация механизма роутинга NEW - BE + BF-9043 [Tech] "
        + "Реализация механизма роутинга - Перейти на новые роуты [FE/ BE]";

    /// <summary>
    /// A cell wider than the ceiling is cut where it is cut, and says so. Without this the
    /// column is padded to the widest value in it and one task title makes every other line
    /// 150 characters of spaces.
    /// </summary>
    [Fact]
    public void ACellWiderThanTheCeilingIsCutAndMarked()
    {
        var text = OutputFormat.Rooms([Entry("room-1", LongName)], new WatcherSettings());

        Assert.Contains(OutputFormat.CellCutMark, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Перейти на новые роуты", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The cut is what bounds the column, so a short name beside a long one is not padded out
    /// to the long one's width.
    /// </summary>
    [Fact]
    public void OneLongNameDoesNotWidenTheColumnForEverybodyElse()
    {
        var text = OutputFormat.Rooms(
            [Entry("room-1", LongName), Entry("room-2", "CRM")],
            new WatcherSettings());

        Assert.All(
            text.Split('\n'),
            line => Assert.True(line.Length < 200, $"line is {line.Length} characters: {line}"));
    }

    /// <summary>
    /// SPEC §11: the client cuts its own answer, because the caller's ceiling would cut it
    /// silently outside our code.
    /// </summary>
    [Fact]
    public void ALongListIsCutToOutputMaxChars()
    {
        var settings = new WatcherSettings { OutputMaxChars = 2000 };
        var rooms = Enumerable.Range(0, 300).Select(at => Entry($"room-{at:000}", $"CRM-{at:000}")).ToList();

        var text = OutputFormat.Rooms(rooms, settings);

        Assert.True(text.Length <= settings.OutputMaxChars, $"answer is {text.Length} characters");
    }

    /// <summary>
    /// And says how much of the list it is. A cut list that looks whole is worse than no list:
    /// triage would call the missing rooms triaged.
    /// </summary>
    [Fact]
    public void ACutListSaysHowManyRoomsAreShownOfHowMany()
    {
        var settings = new WatcherSettings { OutputMaxChars = 2000 };
        var rooms = Enumerable.Range(0, 300).Select(at => Entry($"room-{at:000}", $"CRM-{at:000}")).ToList();

        var text = OutputFormat.Rooms(rooms, settings);
        var last = text.Split('\n')[^1];

        Assert.StartsWith("#", last, StringComparison.Ordinal);
        Assert.Contains("300", last, StringComparison.Ordinal);
    }

    /// <summary>A list that fits says nothing: the summary is a fact about a cut, not decoration.</summary>
    [Fact]
    public void AListThatFitsCarriesNoSummaryLine()
    {
        var text = OutputFormat.Rooms([Entry("room-1", "CRM")], new WatcherSettings());

        Assert.DoesNotContain("#", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §4: the row has two names and the table shows both — <c>name</c> is what a room is
    /// addressed by and what a personal chat's counterpart signs with, <c>fname</c> is what a
    /// person is called.
    /// </summary>
    [Fact]
    public void TheTableCarriesBothNames()
    {
        var entry = Entry("room-1", "Ivan Chsherbakov") with { Name = "i.chsherbakov" };
        var text = OutputFormat.Rooms([entry], new WatcherSettings());

        Assert.Contains("i.chsherbakov", text, StringComparison.Ordinal);
        Assert.Contains("Ivan Chsherbakov", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A channel is called what it is addressed by, and the two columns would carry the same
    /// fifty characters on every line of the table. Empty means "the same as name" — and what it
    /// buys is rooms that would otherwise be dropped off the end by the ceiling.
    /// </summary>
    [Fact]
    public void FnameIsLeftEmptyWhenItRepeatsTheName()
    {
        var entry = Entry("room-1", "CRM-Frontend") with { Name = "CRM-Frontend" };
        var text = OutputFormat.Rooms([entry], new WatcherSettings());

        var row = text.Split('\n')[1];

        Assert.Equal(1, row.Split("CRM-Frontend").Length - 1);
    }

    private static RoomListEntry Entry(string id, string fname) => new()
    {
        RoomId = id,
        Name = id,
        Fname = fname,
        Kind = RoomKind.PrivateGroup,
        Depth = RoomDepth.Unset,
        Attention = RoomAttention.Mentions,
        CachedMessages = 0,
    };
}
