namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3 — the prompt goes to stdin unless the command says where to put it with
/// <c>{prompt}</c>. Measured on a tool that documents piped stdin and does not see it: `cline
/// --json` answered «JSON output mode requires a prompt argument or piped stdin» to a pipe it
/// had been given, and took the same prompt as an argument without complaint.
///
/// What is tested is the quoting, because that is the half decidable without starting anything.
/// The expectations are not an opinion about the rules: every pair below was first run through a
/// real process that printed its own argv back, and all seven came back as the one argument
/// they went in as — multi-line and trailing backslash included.
/// </summary>
public sealed class PromptArgumentTests
{
    [Theory]
    [InlineData("простой промпт", @"""простой промпт""")]
    [InlineData("первая строка\nвторая строка", "\"первая строка\nвторая строка\"")]
    [InlineData(@"он сказал ""готово"" и ушёл", @"""он сказал \""готово\"" и ушёл""")]
    [InlineData(@"путь C:\tmp\ и ещё \\сервер\доля", @"""путь C:\tmp\ и ещё \\сервер\доля""")]
    [InlineData(@"кончается на слэш \", @"""кончается на слэш \\""")]
    [InlineData(@"кончается на \"" слэш и кавычку", @"""кончается на \\\"" слэш и кавычку""")]
    [InlineData("", @"""""")]
    public void APromptIsQuotedAsOneArgument(string prompt, string expected)
    {
        Assert.Equal(expected, ProcessAgentRunner.Quote(prompt));
    }

    /// <summary>
    /// A batch wrapper is the one program that cannot be handed this prompt: cmd.exe re-reads
    /// the command line, and a newline ends a command there. Measured — a <c>.cmd</c> forwarding
    /// its arguments to node was given a quoted three-line argument and passed on the first line
    /// alone, so the classifier got the instructions without the message and answered that no
    /// message had been given.
    /// </summary>
    [Theory]
    [InlineData(@"C:\Users\x\AppData\Roaming\npm\cline.cmd", true)]
    [InlineData("wrapper.BAT", true)]
    [InlineData("claude.exe", false)]
    [InlineData("node", false)]
    [InlineData("/usr/local/bin/cline", false)]
    public void ABatchWrapperIsRecognisedByItsExtension(string program, bool batch)
    {
        Assert.Equal(batch, ProcessAgentRunner.Batch(program));
    }

    /// <summary>
    /// The placeholder is spelled the way it is written in <c>settings.ini</c>, and the constant
    /// is what both the substitution and the refusal name — a second spelling would be a setting
    /// that silently does nothing.
    /// </summary>
    [Fact]
    public void ThePlaceholderIsSpelledWithBraces()
    {
        Assert.Equal("{prompt}", ProcessAgentRunner.PromptPlaceholder);
    }

    /// <summary>
    /// The ceiling leaves room for the program's own full path inside the 32767 characters
    /// Windows gives a command line — the program is resolved to an absolute path before this.
    /// </summary>
    [Fact]
    public void TheArgumentCeilingLeavesRoomForTheProgramPath()
    {
        Assert.InRange(ProcessAgentRunner.ArgumentsMaxChars, 1, 32767 - 512);
    }
}
