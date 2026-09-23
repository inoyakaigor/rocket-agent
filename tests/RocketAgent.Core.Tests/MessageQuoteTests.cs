using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/24 — a forwarded message carries no text of its own. Rocket.Chat writes the body as
/// a bare markdown link and puts the author, the moment and the text into <c>attachments[]</c>,
/// so every read showed an empty line with a URL in it.
///
/// Measured on the live cache: 171 messages whose whole text is such a link, 69 of them with
/// real text in the attachment.
/// </summary>
public sealed class MessageQuoteTests
{
    private static readonly WatcherSettings Roomy =
        new() { OutputMaxChars = 100_000, MessageMaxChars = 10_000 };

    private const string Forward = """
        {"_id":"m-1","msg":"[ ](https://workzone.chat/group/room?msg=old99)",
         "attachments":[{"message_link":"https://workzone.chat/group/room?msg=old99",
                         "author_name":"a.butsina","ts":"2026-09-23T09:25:59.611Z",
                         "text":"Всем привет, новости по подпискам"}]}
        """;

    [Fact]
    public void AForwardedMessageGivesUpItsAuthorMomentAndText()
    {
        Assert.Equal(
            "a.butsina, 2026-09-23T09:25:59.611Z: Всем привет, новости по подпискам",
            MessageQuote.Of(Forward));
    }

    /// <summary>
    /// An uploaded file is an attachment too (SPEC §8) and names no message — it belongs to
    /// get_file, and reading it as a quote would put a file title where somebody's words go.
    /// </summary>
    [Fact]
    public void AnUploadedFileIsNotAQuote()
    {
        var withFile = """
            {"_id":"m-1","msg":"вот отчёт",
             "attachments":[{"title":"report.pdf","title_link":"/file-upload/abc/report.pdf",
                             "text":"report.pdf"}]}
            """;

        Assert.Null(MessageQuote.Of(withFile));
    }

    /// <summary>
    /// A quote of a quote is a link again, and there the chain stops: following it means asking
    /// the server for a message that may not be cached at all, which is the read behind the
    /// caller's back that SPEC §6 refuses. Measured: 4 of the 171.
    /// </summary>
    [Fact]
    public void AQuoteThatIsItselfALinkIsShownAsThatLink()
    {
        var nested = """
            {"_id":"m-1","msg":"[ ](https://workzone.chat/group/room?msg=old99)",
             "attachments":[{"message_link":"https://workzone.chat/group/room?msg=old99",
                             "author_name":"r.tulaganov","ts":"2026-09-23T09:20:00.000Z",
                             "text":"[ ](https://workzone.chat/direct/xyz?msg=older1)"}]}
            """;

        Assert.Equal(
            "r.tulaganov, 2026-09-23T09:20:00.000Z: [ ](https://workzone.chat/direct/xyz?msg=older1)",
            MessageQuote.Of(nested));
    }

    [Fact]
    public void AMessageThatQuotesNothingHasNoQuote()
    {
        Assert.Null(MessageQuote.Of("""{"_id":"m-1","msg":"просто сообщение"}"""));
    }

    /// <summary>
    /// In the transcript it goes under the body, marked as somebody else's words — and still
    /// inside the two-space indent, because a record is read back by that indent alone (§11).
    /// </summary>
    [Fact]
    public void TheTranscriptShowsTheQuoteUnderTheBody()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(Transcripts.Message(
                "m-1",
                "[ ](https://workzone.chat/group/room?msg=old99)",
                raw: Forward)),
            Roomy);

        Assert.Contains(
            "  > a.butsina, 2026-09-23T09:25:59.611Z: Всем привет, новости по подпискам",
            Transcripts.Lines(rendered.Text),
            StringComparer.Ordinal);
    }

    /// <summary>And the record still parses back as one record, quote included.</summary>
    [Fact]
    public void ARecordWithAQuoteIsStillOneRecord()
    {
        var rendered = OutputFormat.Transcript(
            Transcripts.Of(
                Transcripts.Message("m-1", "[ ](https://workzone.chat/group/room?msg=old99)", raw: Forward),
                Transcripts.Message("m-2", "следующее", ts: Transcripts.AsOf.AddMinutes(-1))),
            Roomy);

        Assert.Equal(["m-1", "m-2"], Transcripts.Parse(rendered.Text).Keys.Order());
    }
}
