using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — the cut is ours and it is always declared. The calling process has its own
/// ceiling and would cut a long answer silently, outside our code, so the client cuts first:
/// <c>output_max_chars</c> on the whole answer, <c>message_max_chars</c> on one body, the cut
/// body marked where it breaks, and a last line saying how many messages are shown out of how
/// many and which ones were cut — with their ids, so each can be asked for separately and whole.
/// </summary>
public sealed class OutputTruncationTests
{
    private static readonly WatcherSettings Tight =
        new() { OutputMaxChars = 600, MessageMaxChars = 120 };

    [Fact]
    public void AnswerLongerThanOutputMaxCharsIsCutByTheClientItself()
    {
        var rendered = OutputFormat.Transcript(ManyMessages(40), Tight);

        Assert.True(
            rendered.Text.Length <= Tight.OutputMaxChars,
            $"the answer is {rendered.Text.Length} characters against a ceiling of {Tight.OutputMaxChars}");
    }

    [Fact]
    public void ACutAnswerShowsFewerMessagesThanItHad()
    {
        var rendered = OutputFormat.Transcript(ManyMessages(40), Tight);

        Assert.Equal(40, rendered.TotalMessages);
    }

    /// <summary>Both numbers stand in the answer itself, not only in the data (SPEC §11).</summary>
    [Fact]
    public void ACutAnswerDeclaresHowManyMessagesAreShownOutOfHowMany()
    {
        var rendered = OutputFormat.Transcript(ManyMessages(40), Tight);
        var last = Transcripts.Lines(rendered.Text).Last(line => line.Length > 0);

        Assert.Contains(rendered.ShownMessages.ToString(), last, StringComparison.Ordinal);
        Assert.Contains(rendered.TotalMessages.ToString(), last, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnswerThatFitsIsNotDeclaredCut()
    {
        var rendered = OutputFormat.Transcript(ManyMessages(2), Tight);

        Assert.Equal(rendered.TotalMessages, rendered.ShownMessages);
    }

    /// <summary>
    /// The trap: one 50 KB message is cut by <c>message_max_chars</c> and marked at the break —
    /// it must not arrive whole and it must not arrive silently shortened.
    /// </summary>
    [Fact]
    public void OneHugeMessageIsCutByMessageMaxCharsAndMarkedAtTheBreak()
    {
        var rendered = OutputFormat.Transcript(WithAHugeMessage(), Tight);

        Assert.Contains(OutputFormat.BodyCutMark, rendered.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCutBodyIsNamedByItsOwnIdSoItCanBeAskedForWhole()
    {
        var rendered = OutputFormat.Transcript(WithAHugeMessage(), Tight);

        Assert.Equal(new[] { "m-huge" }, rendered.TruncatedMessageIds.ToArray());
    }

    /// <summary>
    /// And it does not eat the budget of the whole answer: the messages after it are still
    /// there, which is the difference between a declared cut and losing the rest (SPEC §11).
    /// </summary>
    [Fact]
    public void AHugeMessageDoesNotSwallowTheMessagesAfterIt()
    {
        var rendered = OutputFormat.Transcript(WithAHugeMessage(), Tight);

        Assert.Equal(
            new[] { "m-after-1", "m-after-2", "m-huge" },
            Transcripts.Parse(rendered.Text).Keys.Order().ToArray());
    }

    private static RoomTranscript ManyMessages(int count) =>
        Transcripts.Of(Enumerable.Range(0, count)
            .Select(i => Transcripts.Message(
                $"m-{i:D3}",
                $"сообщение номер {i}",
                ts: Transcripts.AsOf.AddMinutes(i - count)))
            .ToArray());

    /// <summary>A 50 KB body with two short messages after it.</summary>
    private static RoomTranscript WithAHugeMessage() =>
        Transcripts.Of(
            Transcripts.Message("m-huge", new string('я', 50_000), ts: Transcripts.AsOf.AddMinutes(-9)),
            Transcripts.Message("m-after-1", "коротко", ts: Transcripts.AsOf.AddMinutes(-8)),
            Transcripts.Message("m-after-2", "тоже коротко", ts: Transcripts.AsOf.AddMinutes(-7)));
}
