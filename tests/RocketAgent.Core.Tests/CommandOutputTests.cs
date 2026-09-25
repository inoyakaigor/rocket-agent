using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/05, «заодно» — what a command said, and not only what number it exited with.
///
/// Both halves were the same defect in two files: the text was read off the error pipe and then
/// dropped one line later, leaving a person with «exited with 1» and a run with an empty report.
/// Measured on 25 September, running <c>rocket-watcher install</c> without administrator
/// rights: the console said <c>'schtasks' exited with 1</c> while <c>schtasks</c> itself had
/// said «Access is denied.»
/// </summary>
public sealed class CommandOutputTests
{
    /// <summary>
    /// The refusal carries the reason. Its own comment already said «"it did not work" is not a
    /// reason» while the code said exactly that.
    /// </summary>
    [Fact]
    public async Task ARefusedCommandSaysWhyAndNotJustThatItFailed()
    {
        var launcher = new RecordingLauncher
        {
            ExitCode = _ => 1,
            Error = _ => "ERROR: Access is denied.",
        };

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Autostart(launcher).InstallAsync());

        Assert.Contains("Access is denied", failure.Message, StringComparison.Ordinal);
        Assert.Contains(ScheduledTaskAutostart.Scheduler, failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And a command that failed silently still names itself and its code: there is nothing else
    /// to say, and a refusal that said nothing at all would be worse than one that says little.
    /// </summary>
    [Fact]
    public async Task ACommandThatFailedWithoutSayingAnythingStillNamesItself()
    {
        var launcher = new RecordingLauncher { ExitCode = _ => 1 };

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Autostart(launcher).InstallAsync());

        Assert.Contains(ScheduledTaskAutostart.Scheduler, failure.Message, StringComparison.Ordinal);
        Assert.Contains("1", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The agent step, the other half. A command that exits zero having said everything on its
    /// error pipe used to end the run <c>done</c> with an empty report — and SPEC §10 calls an
    /// empty report indistinguishable from every other way a message goes unanswered.
    /// </summary>
    [Fact]
    public void WhatWasSaidOnTheErrorPipeIsTheReportWhenThereIsNothingElse()
    {
        Assert.Equal("ничего сделать не вышло", ProcessAgentRunner.Said(string.Empty, "ничего сделать не вышло"));
    }

    /// <summary>
    /// Stdout stays what a report is made of. The classifier's answer is parsed as JSON, so
    /// merging the two pipes would break the step that works to improve the one that fails.
    /// </summary>
    [Fact]
    public void StdoutIsTheReportWheneverThereIsAnyOfIt()
    {
        Assert.Equal(
            """{ "category": "notice" }""",
            ProcessAgentRunner.Said("""{ "category": "notice" }""", "warning: config is old"));
    }

    /// <summary>Whitespace on either pipe is nothing said, not something said.</summary>
    [Fact]
    public void BlankOutputOnBothPipesIsAnEmptyReport()
    {
        Assert.Empty(ProcessAgentRunner.Said("  \n ", "\n"));
    }

    private static ScheduledTaskAutostart Autostart(RecordingLauncher launcher) =>
        new(
            new AutostartTarget
            {
                ExecutablePath = @"C:\Program Files\Igor Zviagintsev\Rocket Agent\rocket-watcher.exe",
                UserRoot = @"X:\fake-appdata",
            },
            launcher,
            new CollectingLog());
}
