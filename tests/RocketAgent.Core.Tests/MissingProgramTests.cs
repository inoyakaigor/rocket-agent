namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/32 — the program named in <c>[agent]</c> is not on this machine.
///
/// Measured 8 October: <c>cline</c> was uninstalled and the classifier line still named it, so
/// every run ended «Агент не справился» with «An error occurred trying to start process 'cline'
/// … Не удается найти указанный файл» — a sentence that says what failed and nothing about what
/// to do. Seven runs died that way before anybody looked.
/// </summary>
public sealed class MissingProgramTests
{
    /// <summary>
    /// The question itself: a name nothing on <c>PATH</c> matches is answered «нет», and the
    /// name is handed back so whoever asked has something to put in the message.
    /// </summary>
    [Fact]
    public void ANameThatIsNotOnThePathIsNotResolved()
    {
        Assert.False(ExecutablePath.TryResolve("нет-такой-программы-" + Guid.NewGuid().ToString("N"), out _));
    }

    /// <summary>
    /// A path is not a name on <c>PATH</c> and is not looked for there: whether that file exists
    /// is the start's own business, and its refusal names the path (SPEC §3).
    /// </summary>
    [Theory]
    [InlineData(@"C:\tools\agent.exe")]
    [InlineData("./agent")]
    [InlineData("tools/agent")]
    public void APathIsTakenAsAnAnswerAndNotSearchedFor(string written)
    {
        Assert.True(ExecutablePath.TryResolve(written, out var resolved));
        Assert.Equal(written, resolved);
    }

    /// <summary>
    /// And something that really is on <c>PATH</c> resolves — otherwise the check above would
    /// refuse every command and the whole step with it. <c>dotnet</c> is here because this test
    /// is running under it.
    /// </summary>
    [Fact]
    public void AProgramThatIsOnThePathResolvesToItsFile()
    {
        Assert.True(ExecutablePath.TryResolve("dotnet", out var resolved));
        Assert.True(File.Exists(resolved), resolved);
    }

    /// <summary>
    /// Nothing is remembered between calls: the person reinstalls what the last run complained
    /// about and the next run has to find it, without the watcher being restarted. That is the
    /// one behaviour the fix was asked for by name.
    /// </summary>
    [Fact]
    public void TheAnswerFollowsTheDiskAndIsNotCached()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rocket-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var program = Path.Combine(folder, "позже-поставим.cmd");

        var path = Environment.GetEnvironmentVariable("PATH");

        try
        {
            Environment.SetEnvironmentVariable("PATH", folder + Path.PathSeparator + path);

            Assert.False(ExecutablePath.TryResolve("позже-поставим.cmd", out _));

            File.WriteAllText(program, "@echo off\n");

            Assert.True(ExecutablePath.TryResolve("позже-поставим.cmd", out var resolved));
            Assert.Equal(program, resolved);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            Directory.Delete(folder, recursive: true);
        }
    }
}
