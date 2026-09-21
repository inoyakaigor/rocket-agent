namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10 — the verdict is read out of whatever the configured command printed, and a command
/// is free to print its own working out above the answer.
///
/// Measured on a tool whose reasoning was printed before the answer and read «The JSON should
/// be: {"category":"notice"…}» — braces in prose. The old rule, from the first brace to the
/// last one, sliced across that and reported a malformed answer about an answer that was sitting
/// there. The last object is the answer; everything before it was the working out.
/// </summary>
public sealed class ClassifierPreambleTests
{
    [Fact]
    public void AnAnswerAfterReasoningThatTalksAboutJsonIsStillRead()
    {
        var answer = """
            [thinking] The user wants one JSON object. The JSON should be:
            {"category":"notice","reason":"about to be written"}
            This is a simple request.

            {"category":"question","reason":"нужен ответ"}
            """;

        Assert.Equal("question", ProcessAgentRunner.Verdict(answer).Category);
    }

    /// <summary>
    /// A reporter that prints an object per event is stepped over rather than parsed: those
    /// objects carry neither a category nor a wrapper's payload, so none of them is an answer.
    /// </summary>
    [Fact]
    public void EventObjectsAroundTheAnswerAreSteppedOver()
    {
        var answer = """
            {"ts":"2026-09-21T16:14:05.237Z","type":"hook_event","hookEventName":"agent_start"}
            {"ts":"2026-09-21T16:14:06.100Z","type":"agent_event","event":{"type":"iteration_start"}}
            {"category":"action","reason":"надо разлить"}
            {"ts":"2026-09-21T16:14:09.000Z","type":"agent_event","event":{"type":"iteration_end"}}
            """;

        Assert.Equal("action", ProcessAgentRunner.Verdict(answer).Category);
    }

    /// <summary>
    /// The wrapper of a command that reports its own run still counts, and still only one level
    /// deep: it is recognised by carrying a string <c>result</c> rather than by the name of the
    /// program that printed it.
    /// </summary>
    [Fact]
    public void AWrappedAnswerAfterAPreambleIsStillUnwrapped()
    {
        var answer = """
            starting up, this may take a moment {not json}
            {"type":"result","is_error":false,"result":"{\"category\":\"notice\",\"reason\":\"к сведению\"}"}
            """;

        Assert.Equal("notice", ProcessAgentRunner.Verdict(answer).Category);
    }

    /// <summary>
    /// An object with no category at all is still diagnosed as one — «answered without a
    /// category» names the prompt and the category list, which is where a reader should look.
    /// The alternative, «did not answer with JSON», sends them to the wrong place.
    /// </summary>
    [Fact]
    public void AnObjectWithoutACategoryIsDiagnosedAsSuch()
    {
        var refusal = Assert.Throws<InvalidOperationException>(
            () => ProcessAgentRunner.Verdict("""{"reason":"передумал"}"""));

        Assert.Contains("without a 'category'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>And text with no object in it at all is the other diagnosis.</summary>
    [Fact]
    public void TextWithNoObjectIsReportedAsNotJson()
    {
        var refusal = Assert.Throws<InvalidOperationException>(
            () => ProcessAgentRunner.Verdict("I am afraid I cannot do that"));

        Assert.Contains("did not answer with JSON", refusal.Message, StringComparison.Ordinal);
    }
}
