namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10, step 1: the answer of <c>[agent] classifier</c> is the JSON
/// <c>{ "category", "reason" }</c>, and anything else is a failed run rather than a guess. What
/// the spec does not say is that the answer arrives alone — and the command §3 actually
/// configures, <c>claude -p --output-format json</c>, never prints it alone. It prints a run
/// envelope (<c>type</c>, <c>subtype</c>, <c>session_id</c>, <c>usage</c>, <c>total_cost_usd</c>
/// and a dozen more) and puts the model's own text into a <c>result</c> string.
///
/// Reading <c>category</c> off the top level of that envelope finds nothing, so every single
/// classification of the shipped configuration fails with «answered without a 'category'» —
/// measured live, three runs, about $0.83 spent to learn it. These tests pin the shapes that
/// must be read and the shapes that must be refused, because the difference between them is the
/// difference between a watcher that classifies and one that only bills.
///
/// They are the only tests of <see cref="ProcessAgentRunner"/>, and deliberately so: the rest of
/// it starts a process, and a test that started <c>claude -p</c> would be testing the machine.
/// Reading the answer is the one part that is decidable without one.
/// </summary>
public sealed class ClassifierAnswerShapeTests
{
    /// <summary>
    /// The envelope as <c>claude -p --output-format json</c> really prints it, keys and all. A
    /// two-field stub would pass against a reader that merely looked for <c>result</c> next to
    /// <c>category</c>; only the real thing proves the metadata around the answer is stepped
    /// over rather than tripped on.
    /// </summary>
    private const string MeasuredEnvelope = """
        {
          "type": "result",
          "subtype": "success",
          "is_error": false,
          "duration_ms": 7412,
          "duration_api_ms": 7108,
          "num_turns": 1,
          "result": "{ \"category\": \"notice\", \"reason\": \"проверка\" }",
          "session_id": "9f3c1b7e-2d40-4a55-8c11-6b0e2f7a91cd",
          "total_cost_usd": 0.2764,
          "usage": { "input_tokens": 4, "output_tokens": 38, "cache_read_input_tokens": 14203 },
          "modelUsage": { "claude-opus-4": { "inputTokens": 4, "outputTokens": 38 } },
          "permission_denials": [],
          "queued_turn_count": 0,
          "stop_reason": "end_turn",
          "subagent_stats": {},
          "terminal_reason": "success",
          "time_to_request_ms": 118,
          "ttft_ms": 1904,
          "ttft_stream_ms": 1871,
          "fast_mode_state": "off",
          "fast_mode_disabled_reason": "not_requested",
          "api_error_status": null,
          "uuid": "0d9a5c3e-77b1-4f2a-9e46-2a8c5d1f4b60"
        }
        """;

    /// <summary>
    /// The shape the prompt asks for, printed by a command with no envelope — <c>executor</c> in
    /// §3 is plain <c>claude -p</c>, and a user may well point <c>classifier</c> at the same.
    /// Whatever else this reader learns to accept, it may not stop accepting the documented
    /// answer.
    /// </summary>
    [Fact]
    public void ABareVerdictIsReadAsItself()
    {
        var verdict = ProcessAgentRunner.Verdict("""
            { "category": "action", "reason": "просят поднять стенд crm-frontend" }
            """);

        Assert.Equal("action", verdict.Category);
        Assert.Equal("просят поднять стенд crm-frontend", verdict.Reason);
    }

    /// <summary>
    /// The defect itself. This is the exact stdout of the configured command; while this test
    /// fails the watcher cannot classify anything at all with the settings it ships with.
    /// </summary>
    [Fact]
    public void TheAnswerIsTakenOutOfTheEnvelopeOfOutputFormatJson()
    {
        var verdict = ProcessAgentRunner.Verdict(MeasuredEnvelope);

        Assert.Equal("notice", verdict.Category);
        Assert.Equal("проверка", verdict.Reason);
    }

    /// <summary>
    /// Models fence their JSON even when told to answer with JSON only, and the fence is the
    /// model's habit rather than the command's — so it arrives bare as readily as wrapped. A
    /// reader that chokes on three backticks turns a correct classification into a failed run.
    /// </summary>
    [Fact]
    public void AFencedAnswerIsReadThroughTheFence()
    {
        var verdict = ProcessAgentRunner.Verdict(
            "```json\n{ \"category\": \"question\", \"reason\": \"нужен мой ответ\" }\n```");

        Assert.Equal("question", verdict.Category);
        Assert.Equal("нужен мой ответ", verdict.Reason);
    }

    /// <summary>
    /// And the same fence one level down, which is where it actually showed up: the envelope
    /// carries the model's text verbatim, fence included. Unwrapping and unfencing have to
    /// compose, or the commonest real answer is the one shape neither handles.
    /// </summary>
    [Fact]
    public void AFencedAnswerInsideTheEnvelopeIsReadThroughBothLayers()
    {
        var verdict = ProcessAgentRunner.Verdict("""
            {
              "type": "result",
              "subtype": "success",
              "is_error": false,
              "num_turns": 1,
              "result": "```json\n{ \"category\": \"digest\", \"reason\": \"статусы CI\" }\n```",
              "session_id": "5c2e8a41-9b3d-4c07-a1f8-3e6b9d2c5f18",
              "total_cost_usd": 0.1902,
              "uuid": "b71d4f60-8c25-49ae-93f1-0a7e5c2d6b34"
            }
            """);

        Assert.Equal("digest", verdict.Category);
        Assert.Equal("статусы CI", verdict.Reason);
    }

    /// <summary>
    /// A model that explains itself before and after the object has still answered. Refusing
    /// prose costs a correct verdict and buys nothing: the object is unambiguous, there is one
    /// of it, and the words around it are not a second candidate.
    /// </summary>
    [Fact]
    public void ProseAroundTheAnswerDoesNotHideIt()
    {
        var verdict = ProcessAgentRunner.Verdict(
            "Разобрал сообщение, это просьба о действии.\n"
            + "{ \"category\": \"action\", \"reason\": \"перезапустить сборку\" }\n"
            + "Надеюсь, это то, что нужно.");

        Assert.Equal("action", verdict.Category);
        Assert.Equal("перезапустить сборку", verdict.Reason);
    }

    /// <summary>
    /// <c>is_error</c> means the command exited zero while the agent behind it failed — a rate
    /// limit, a refusal, an API error. SPEC §10 puts the text of a failure into <c>report</c>,
    /// and that report is the only place the reason survives; losing it leaves a human staring
    /// at a failed run with nothing to act on.
    /// </summary>
    [Fact]
    public void AnEnvelopeThatReportsItsOwnFailureCarriesTheReasonOut()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessAgentRunner.Verdict("""
            {
              "type": "result",
              "subtype": "error_during_execution",
              "is_error": true,
              "num_turns": 1,
              "result": "Claude AI usage limit reached, resets at 18:00",
              "session_id": "c40a9b2e-6d13-4f88-a25c-7e1b3d0f9a46",
              "total_cost_usd": 0.0,
              "uuid": "3e8c1a75-42b9-4d60-8f13-9c5e7a2b6d04"
            }
            """));

        Assert.Contains(
            "Claude AI usage limit reached, resets at 18:00",
            refusal.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The same failure must not be reported as a missing key. «Answered without a 'category'»
    /// sends the reader to the prompt and the category list, which are both fine — a wrong
    /// diagnosis costs more time than no diagnosis, and this is precisely the message the
    /// current code produces here.
    /// </summary>
    [Fact]
    public void AnEnvelopeThatReportsItsOwnFailureIsNotBlamedOnAMissingCategory()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessAgentRunner.Verdict("""
            {
              "type": "result",
              "subtype": "error_during_execution",
              "is_error": true,
              "num_turns": 2,
              "result": "API error: 529 overloaded_error",
              "session_id": "7b1f5d3a-0c92-4e46-b83d-1a5c9e2f7b60",
              "total_cost_usd": 0.0,
              "uuid": "a259c1d4-3b70-4e18-95af-6d0c8b2e4f71"
            }
            """));

        Assert.DoesNotContain("without a 'category'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An envelope whose <c>result</c> is plain prose — the model answered in words instead of
    /// JSON. There is no object to read and none to invent: SPEC §10 would rather record a
    /// failed run than file a message under a category nobody named.
    /// </summary>
    [Fact]
    public void AnEnvelopeWhoseResultHoldsNoObjectIsRefusedWithThatResultQuoted()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessAgentRunner.Verdict("""
            {
              "type": "result",
              "subtype": "success",
              "is_error": false,
              "result": "Пожалуй, это стоит обсудить с человеком.",
              "uuid": "e18b6042-5a7c-4f39-8d2b-0c93a7e5f146"
            }
            """));

        Assert.Contains("did not answer with JSON", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(
            "Пожалуй, это стоит обсудить с человеком.",
            refusal.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Well-formed JSON that simply names no category — the one case today's message describes
    /// correctly. Widening what counts as an answer must not widen what counts as this failure:
    /// the message has to keep pointing at the missing key.
    /// </summary>
    [Fact]
    public void JsonThatNamesNoCategoryKeepsSayingSo()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessAgentRunner.Verdict("""
            { "reason": "не смог определить", "confidence": 0.4 }
            """));

        Assert.Contains("without a 'category'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the same absence one level down: an envelope whose <c>result</c> is a proper object
    /// that just lacks the key. Unwrapping must not turn a missing category into «not JSON» —
    /// the two failures send a human to different places.
    /// </summary>
    [Fact]
    public void AnEnvelopeWhoseAnswerNamesNoCategoryKeepsSayingSo()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessAgentRunner.Verdict("""
            {
              "type": "result",
              "subtype": "success",
              "is_error": false,
              "result": "{ \"reason\": \"ни одна категория не подошла\" }",
              "uuid": "6f2a9c58-1e34-4b7d-90c6-8a5f3b1d2e07"
            }
            """));

        Assert.Contains("without a 'category'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Not JSON and no object anywhere in it — a shell error, a stack trace, a usage banner. The
    /// text is quoted back because it is the whole of what is known about the failure, and §10
    /// sends exactly that into <c>report</c>.
    /// </summary>
    [Fact]
    public void AnAnswerWithNoObjectInItAtAllIsRefusedWithItsTextQuoted()
    {
        var refusal = Assert.Throws<InvalidOperationException>(
            () => ProcessAgentRunner.Verdict("claude: command not found"));

        Assert.Contains("did not answer with JSON", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("claude: command not found", refusal.Message, StringComparison.Ordinal);
    }
}
