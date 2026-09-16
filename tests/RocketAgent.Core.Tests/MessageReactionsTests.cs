using System.Text.Json;
using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/20 — the reactions cached in <c>raw</c> reach the transcript, named by the
/// embedded emoji table. The shape under test is the one measured on the live cache:
/// <c>{":blue_heart:":{"usernames":["i.zviagintsev"]}}</c>.
/// </summary>
public sealed class MessageReactionsTests
{
    private static readonly WatcherSettings Roomy =
        new() { OutputMaxChars = 100_000, MessageMaxChars = 10_000 };

    [Fact]
    public void AShortcodeIsShownAsTheSymbolWithWhoSetIt()
    {
        var rendered = MessageReactions.Of(Reactions(("white_check_mark", ["o.popov"])));

        Assert.Equal("✅ o.popov", rendered);
    }

    /// <summary>
    /// A symbol built of several code points — the skin tone variants Rocket.Chat sends as
    /// their own shortcode. Joining the code points of the key is the whole derivation of the
    /// table, so an entry with two of them is the case that proves it.
    /// </summary>
    [Fact]
    public void AMultiCodePointSymbolSurvivesTheTable()
    {
        var rendered = MessageReactions.Of(Reactions(("thumbsup_tone1", ["i.zviagintsev"])));

        Assert.Equal("👍🏻 i.zviagintsev", rendered);
    }

    /// <summary>
    /// The drift case, and the reason nothing is ever marked as a custom emoji: <c>:iphone:</c>
    /// is a plain 📱 that emoji-toolkit 9 renamed to <c>:mobile_phone:</c>, so a name our table
    /// misses is not evidence of a workspace image. It goes out as it came in, colons and all.
    /// </summary>
    [Fact]
    public void AnUnknownShortcodeGoesOutAsItCameIn()
    {
        var rendered = MessageReactions.Of(Reactions(("iphone", ["i.zviagintsev"])));

        Assert.Equal(":iphone: i.zviagintsev", rendered);
    }

    /// <summary>
    /// The 255-username poll measured in the live cache renders in 3014 characters, which would
    /// be fifteen times the message it is attached to. The names give way to their number and
    /// the emoji stays.
    /// </summary>
    [Fact]
    public void TooManyNamesGiveWayToTheirNumber()
    {
        var crowd = Enumerable.Range(1, 255).Select(n => $"user{n}").ToArray();

        var rendered = MessageReactions.Of(Reactions(("thumbsup", crowd)));

        Assert.Equal("👍 ×255", rendered);
        Assert.True(rendered!.Length <= MessageReactions.SegmentMaxChars);
    }

    /// <summary>
    /// Past the ceiling whole emoji are dropped and their number is said outright — the rule
    /// §11 already follows for a table and for a transcript. The most used stay: the one with
    /// two people outranks the ones with one.
    /// </summary>
    [Fact]
    public void PastTheCeilingWholeEmojiAreDroppedAndCounted()
    {
        string[] crowded = ["thumbsup", "ok_hand", "pray", "heart", "grin", "tada", "rocket", "wave", "clap", "star", "zap", "eyes"];

        var many = crowded
            .Select((shortcode, n) => (shortcode, (string[])[$"a.long.username{n}"]))
            .Prepend(("fire", ["o.popov", "j.gordienko"]))
            .ToArray();

        var rendered = MessageReactions.Of(Reactions(many))!;

        Assert.StartsWith("🔥 o.popov j.gordienko", rendered, StringComparison.Ordinal);
        Assert.Matches(@"\+\d+$", rendered);
        Assert.True(rendered.Length <= MessageReactions.SegmentMaxChars);
    }

    [Fact]
    public void AMessageNobodyReactedToSaysNothing()
    {
        Assert.Null(MessageReactions.Of("""{"_id":"m-1"}"""));
    }

    /// <summary>The whole way through: the metadata line of the transcript carries it (SPEC §11).</summary>
    [Fact]
    public void TheTranscriptMetadataLineCarriesTheReactions()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(Transcripts.Message(
                "m-1",
                "готово",
                raw: Reactions(("white_check_mark", ["o.popov"]), ("eyes", ["j.gordienko"])))),
            Roomy);

        var metadata = Transcripts.Lines(rendered.Text).Single(line => Transcripts.IdOf(line) == "m-1");

        Assert.Contains("reactions=✅ o.popov, 👀 j.gordienko", metadata, StringComparison.Ordinal);
    }

    /// <summary>A server response carrying exactly these reactions, built the way the server spells them.</summary>
    private static string Reactions(params (string Shortcode, string[] Usernames)[] reactions)
    {
        var body = reactions.ToDictionary(
            reaction => $":{reaction.Shortcode}:",
            reaction => new { usernames = reaction.Usernames });

        return JsonSerializer.Serialize(new { _id = "m-1", reactions = body });
    }
}
