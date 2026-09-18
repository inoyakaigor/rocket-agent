using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — messages are a line-by-line transcript: a room header with freshness and
/// coverage, then a metadata line and a two-space-indented body per message. A table is refused
/// for exactly one reason — the body is multi-line and unbounded, and a cell can hold it only by
/// breaking the newlines or cutting the text.
/// </summary>
public sealed class OutputTranscriptTests
{
    private static readonly WatcherSettings Roomy =
        new() { OutputMaxChars = 100_000, MessageMaxChars = 10_000 };

    [Fact]
    public void TranscriptOpensWithARoomHeaderCarryingFreshness()
    {
        var rendered = OutputFormat.Transcript(Transcripts.Of(Transcripts.Message("m-1", "готово")), Roomy);

        Assert.Contains(RocketTime.ToIso(Transcripts.AsOf), Transcripts.Header(rendered.Text)[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The coverage bounds are part of the header, so an answer with no messages in it still
    /// says whether the range was read (SPEC §6, §11).
    /// </summary>
    [Fact]
    public void TranscriptHeaderCarriesTheLowerBoundOfCoverage()
    {
        var rendered = OutputFormat.Transcript(Transcripts.Of(Transcripts.Message("m-1", "готово")), Roomy);

        Assert.Contains(
            RocketTime.ToIso(Transcripts.CoverageFrom),
            string.Join('\n', Transcripts.Header(rendered.Text)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void EveryMessageGetsAMetadataLineWithItsOwnId()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(
                Transcripts.Message("m-1", "первое", ts: Transcripts.AsOf.AddMinutes(-9)),
                Transcripts.Message("m-2", "второе", ts: Transcripts.AsOf.AddMinutes(-8))),
            Roomy);

        Assert.Equal(new[] { "m-1", "m-2" }, Transcripts.Parse(rendered.Text).Keys.Order().ToArray());
    }

    [Fact]
    public void MetadataLineNamesTheAuthor()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(Transcripts.Message("m-1", "готово", author: "a.petrov")),
            Roomy);

        var metadata = Transcripts.Lines(rendered.Text).Single(line => Transcripts.IdOf(line) == "m-1");

        Assert.Contains("a.petrov", metadata, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryBodyLineIsIndentedByTwoSpaces()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(Transcripts.Message("m-1", "первая строка\nвторая строка")),
            Roomy);

        Assert.Equal(
            new[] { "  первая строка", "  вторая строка" },
            Transcripts.Lines(rendered.Text).Where(line => line.Contains("строка", StringComparison.Ordinal)).ToArray());
    }

    /// <summary>
    /// The trap, and the whole reason a table was refused: a body with newlines, a pipe and an
    /// empty line inside it stays unambiguously parseable. The empty line is part of the case —
    /// records are separated by an empty line, so an unindented one inside a body would split
    /// the record in two.
    /// </summary>
    [Fact]
    public void BodyWithNewlinesAPipeAndAnEmptyLineSurvivesTheRoundTrip()
    {
        const string body = "первая | вторая\n\n| колонка | ещё |\nконец";
        var rendered = OutputFormat.Transcript(Transcripts.Of(Transcripts.Message("m-1", body)), Roomy);

        Assert.Equal(body, Transcripts.Parse(rendered.Text)["m-1"]);
    }

    /// <summary>
    /// And such a body does not turn into two records: the pipe is text, not a column separator
    /// (SPEC §11).
    /// </summary>
    [Fact]
    public void BodyWithAPipeDoesNotBecomeASecondRecord()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(Transcripts.Message("m-1", "первая | вторая\n\n| колонка |")),
            Roomy);

        Assert.Single(Transcripts.Parse(rendered.Text));
    }

    /// <summary>
    /// The output is caught by the caller as bytes, so Cyrillic and emoji reach the agent
    /// whatever the terminal font is (SPEC §11).
    /// </summary>
    [Fact]
    public void CyrillicAndEmojiComeThroughUnharmed()
    {
        const string body = "Отчёт готов 🚀 ёлки-палки";
        var rendered = OutputFormat.Transcript(Transcripts.Of(Transcripts.Message("m-1", body)), Roomy);

        Assert.Equal(body, Transcripts.Parse(rendered.Text)["m-1"]);
    }

    /// <summary>
    /// docs/bugs/21 — the mark belongs on the metadata line. The MCP answer has always carried
    /// it, so a transcript without it made the two surfaces of §11 say different things about
    /// one message; and it is sometimes the only thing tying a message to the person, because a
    /// mention of his team puts no name in the text.
    /// </summary>
    [Fact]
    public void TheMetadataLineCarriesTheMentionsMark()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(Transcripts.Message("m-1", "гляньте @CRM", mentionsMe: MentionsMeState.Personal)),
            Roomy);

        var metadata = Transcripts.Lines(rendered.Text).Single(line => Transcripts.IdOf(line) == "m-1");

        Assert.Contains("mentions_me=personal", metadata, StringComparison.Ordinal);
    }

    /// <summary>
    /// And stays off it when the message does not concern the user, which is almost every
    /// message: a word repeated on every line is a word nobody reads.
    /// </summary>
    [Fact]
    public void AMessageThatDoesNotConcernTheUserCarriesNoMark()
    {
        var rendered = OutputFormat.Transcript(Transcripts.Of(Transcripts.Message("m-1", "готово")), Roomy);

        Assert.DoesNotContain("mentions_me", rendered.Text, StringComparison.Ordinal);
    }
}
