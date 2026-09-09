using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10 — what the executor is told about the world it runs in.
///
/// Measured, twice. First the failure: an agent asked to deal with a merge request answered
/// "ОТКАЗ: команда требует подтверждения — сессия неинтерактивная, так что запросить разрешение
/// не получится". Then the plan: asked what it would need, a real agent listed
/// <c>glab api</c> against the MR, <c>git fetch</c> and <c>git log</c> in a local clone,
/// <c>Read</c> and <c>Grep</c> over the diff — and, at the end, replying to the room. That last
/// one it cannot do: SPEC §1 makes this client read-only towards Rocket.Chat, and an executor
/// that plans an answer nobody will send has wasted the run.
/// </summary>
public sealed class ExecutorPromptTests
{
    [Fact]
    public void TheExecutorIsToldNobodyCanAnswerAPrompt() =>
        Assert.Contains("неинтерактив", Prompt(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// And what to do instead of asking: §10 already has the shape — say what a person has to do
    /// and stop. Without this the agent invents its own, which was "ОТКАЗ" and nothing else.
    /// </summary>
    [Fact]
    public void TheExecutorIsToldToReportInsteadOfAsking() =>
        Assert.Contains("отчёт", Prompt(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The one credential question that matters here, answered up front: glab is already
    /// authorised on this machine and holds its own token. Measured — <c>glab api user</c>
    /// answers with stdin closed. An agent that does not know this asks for a token nobody is
    /// allowed to give it.
    /// </summary>
    [Fact]
    public void TheExecutorIsToldThatGlabIsAlreadyAuthorised() =>
        Assert.Contains("glab", Prompt(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The SSO expiry is the one failure a person must fix, and the wrong reaction to it is
    /// retrying paths and regenerating keys — which is what the user's own notes say people do.
    /// </summary>
    [Fact]
    public void TheExecutorIsToldWhatAnExpiredSsoSessionMeans() =>
        Assert.Contains("SSO", Prompt(), StringComparison.Ordinal);

    /// <summary>
    /// And that it cannot write to the chat. This is the gap the measurement found: the agent
    /// planned to answer in the room, which §1 forbids.
    /// </summary>
    [Fact]
    public void TheExecutorIsToldItCannotAnswerInTheChat() =>
        Assert.Contains("Rocket.Chat", Prompt(), StringComparison.Ordinal);

    /// <summary>The message itself is still there — the prompt is context, not a replacement.</summary>
    [Fact]
    public void TheMessageItselfIsStillInThePrompt() =>
        Assert.Contains("нужен аппрув", Prompt(), StringComparison.Ordinal);

    private static string Prompt()
    {
        var world = new TestWorld();
        var room = world.AddRoom("room-crm-frontend");

        world.Agents.Enqueue(new CachedMessage
        {
            Id = "msg-1",
            RoomId = room.Id,
            Author = "o.popov",
            Ts = TestWorld.Now,
            UpdatedAt = TestWorld.Now,
            Text = "crm connector фикс, нужен аппрув",
            MentionsMe = MentionsMeState.Personal,
            Raw = "{}",
        });

        return ProcessAgentRunner.ExecutorPrompt(new ExecutorRequest
        {
            Command = "claude -p",
            Category = TestWorld.SpecAgent.Categories[0],
            Message = world.Messages.Find("msg-1") ?? new CachedMessage
            {
                Id = "msg-1",
                RoomId = room.Id,
                Author = "o.popov",
                Ts = TestWorld.Now,
                UpdatedAt = TestWorld.Now,
                Text = "crm connector фикс, нужен аппрув",
                MentionsMe = MentionsMeState.Personal,
                Raw = "{}",
            },
        });
    }
}
