namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/15 — the settings file an installation writes when there is none (SPEC §3).
///
/// The reason it carries every key, including the ones with a default: a key that lives only in
/// the code is a trap. Measured twice in one day — notify_max_age_minutes was in the spec,
/// absent from the live file and missing from the parser, and experimental_auto_triage follows
/// the build configuration, so an installed Release watcher would have gone quiet without a
/// word.
/// </summary>
public sealed class SettingsTemplateTests
{
    /// <summary>
    /// The one rule that matters more than the rest: an existing file is never touched. It holds
    /// the token and whatever the person has since decided.
    /// </summary>
    [Fact]
    public void AnExistingFileIsLeftExactlyAsItWas()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "settings.ini");
        File.WriteAllText(path, "[server]\ntoken = мой-токен\n");

        Assert.False(SettingsTemplate.WriteIfAbsent(path));
        Assert.Equal("[server]\ntoken = мой-токен\n", File.ReadAllText(path));
    }

    [Fact]
    public void AMissingFileIsWritten()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "nested", "settings.ini");

        Assert.True(SettingsTemplate.WriteIfAbsent(path));
        Assert.True(File.Exists(path));
    }

    /// <summary>
    /// Every key the watcher reads is in the file. This is the test that catches the trap the
    /// bug is about: a key added to the parser and forgotten here would be a default nobody can
    /// see.
    /// </summary>
    [Theory]
    [InlineData("poll_seconds")]
    [InlineData("notify_max_age_minutes")]
    [InlineData("reader_max_pages")]
    [InlineData("queue_max_age_hours")]
    [InlineData("silence_minutes")]
    [InlineData("experimental_auto_triage")]
    [InlineData("output_max_chars")]
    [InlineData("message_max_chars")]
    [InlineData("classifier")]
    [InlineData("executor")]
    [InlineData("working_dir")]
    [InlineData("timeout_minutes")]
    [InlineData("auto_modes")]
    [InlineData("notify_kinds")]
    public void TheTemplateCarriesEveryKey(string key)
    {
        Assert.Contains(key, Written(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The token is left empty on purpose: filling it is a person's step (SPEC §3), and a
    /// template that shipped one would be a credential in a file somebody else wrote.
    /// </summary>
    [Fact]
    public void TheTokenIsLeftEmpty()
    {
        var line = Written()
            .Split('\n')
            .Single(line => line.TrimStart().StartsWith("token", StringComparison.Ordinal));

        Assert.Equal("token   =", line.Trim());
    }

    /// <summary>
    /// A fresh install does not raise agents by itself. That switch is what spends money with
    /// nobody around, and the person turns it on once they have read what it does (docs/bugs/22).
    /// </summary>
    [Fact]
    public void AFreshInstallDoesNotRaiseAgentsByItself()
    {
        Assert.Contains("experimental_auto_triage = false", Written(), StringComparison.Ordinal);
    }

    /// <summary>
    /// And when it is turned on, it starts with the two modes that only read and retell
    /// (docs/bugs/22). <c>execute</c> lets a message out of a chat set the agent going, and the
    /// shipped file is not where that gets decided for somebody.
    /// </summary>
    [Fact]
    public void AFreshInstallLetsTheAgentActOnNothing()
    {
        var line = Written()
            .Split('\n')
            .Single(line => line.TrimStart().StartsWith("auto_modes", StringComparison.Ordinal));

        Assert.Equal("auto_modes = digest, notify", line.Trim());
    }

    /// <summary>
    /// And a fresh install does not raise a second notification about a message the official
    /// Rocket.Chat client has already raised one about (docs/bugs/26, docs/bugs/04). The word is
    /// in the file to be put back, which is what makes this a default and not a removal.
    /// </summary>
    [Fact]
    public void AFreshInstallDoesNotDoubleUpOnMessageNotifications()
    {
        var line = Written()
            .Split('\n')
            .Single(line => line.TrimStart().StartsWith("notify_kinds", StringComparison.Ordinal));

        Assert.Equal(
            "notify_kinds = agent_done, agent_noticed, agent_waiting_user, agent_failed",
            line.Trim());
    }

    /// <summary>The template as the installer writes it.</summary>
    private static string Written()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "settings.ini");
        SettingsTemplate.WriteIfAbsent(path);

        return File.ReadAllText(path).ReplaceLineEndings("\n");
    }

    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "rocket-settings-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
