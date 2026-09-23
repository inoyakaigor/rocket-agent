namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/15 and docs/bugs/19 — the skills laid out where a session can see them.
///
/// They live in the project's <c>.claude/skills/</c>, so they exist only for a session opened in
/// that folder, and the sessions that need them are opened in the user's work folder. Measured
/// twice: one session asked for «описание задачи и чат по ней» never touched Rocket.Chat, and a
/// second, asked about a notification «в чате», went to GitLab and then asked the person which
/// messenger they meant.
/// </summary>
public sealed class SkillLayoutTests
{
    [Fact]
    public void EverySkillIsWrittenIntoTheUsersOwnFolder()
    {
        using var home = new TempHome();

        var written = SkillLayout.Install(home.Path);

        Assert.Equal(SkillLayout.Names.Count, written.Count);
        Assert.All(SkillLayout.Names, name => Assert.True(
            File.Exists(Path.Combine(home.Path, ".claude", "skills", name, "SKILL.md"))));
    }

    /// <summary>
    /// The shipped text is the project's own file and not a second copy: two texts under two
    /// paths are two texts that drift.
    /// </summary>
    [Fact]
    public void WhatIsWrittenIsWhatTheRepositoryUses()
    {
        using var home = new TempHome();
        SkillLayout.Install(home.Path);

        var written = File.ReadAllBytes(
            Path.Combine(home.Path, ".claude", "skills", "rocket-digest", "SKILL.md"));

        Assert.Equal(SkillLayout.Shipped("rocket-digest"), written);
    }

    /// <summary>
    /// A file already there is left alone — the same rule as settings.ini. A person may have
    /// adjusted a skill to their own habits, and repairing that back to the shipped text would
    /// be taking work away.
    /// </summary>
    [Fact]
    public void ASkillThePersonEditedIsNotOverwritten()
    {
        using var home = new TempHome();
        SkillLayout.Install(home.Path);

        var path = Path.Combine(home.Path, ".claude", "skills", "rocket-runs", "SKILL.md");
        File.WriteAllText(path, "мой собственный текст");

        Assert.Empty(SkillLayout.Install(home.Path));
        Assert.Equal("мой собственный текст", File.ReadAllText(path));
    }

    /// <summary>
    /// Uninstall takes back what it wrote, because a skill left behind calls a binary that is no
    /// longer installed.
    /// </summary>
    [Fact]
    public void UninstallRemovesTheSkillsItWrote()
    {
        using var home = new TempHome();
        SkillLayout.Install(home.Path);

        var (removed, kept) = SkillLayout.Uninstall(home.Path);

        Assert.Equal(SkillLayout.Names.Count, removed.Count);
        Assert.Empty(kept);
        Assert.False(Directory.Exists(Path.Combine(home.Path, ".claude", "skills", "rocket-runs")));
    }

    /// <summary>
    /// And leaves behind the one the person changed, saying so. Deleting it would be the
    /// uninstaller throwing away something it did not write.
    /// </summary>
    [Fact]
    public void UninstallKeepsASkillThePersonChanged()
    {
        using var home = new TempHome();
        SkillLayout.Install(home.Path);

        var mine = Path.Combine(home.Path, ".claude", "skills", "rocket-triage", "SKILL.md");
        File.WriteAllText(mine, "мой собственный текст");

        var (removed, kept) = SkillLayout.Uninstall(home.Path);

        Assert.Equal([mine], kept);
        Assert.True(File.Exists(mine));
        Assert.Equal(SkillLayout.Names.Count - 1, removed.Count);
    }

    /// <summary>
    /// The comparison is by content and not by length: a skill is usually edited by a line or
    /// two, and two files of the same size saying different things is the case this must catch.
    /// </summary>
    [Fact]
    public void ASkillChangedWithoutChangingItsLengthIsStillKept()
    {
        using var home = new TempHome();
        SkillLayout.Install(home.Path);

        var mine = Path.Combine(home.Path, ".claude", "skills", "rocket-digest", "SKILL.md");
        var shipped = File.ReadAllBytes(mine);
        shipped[^1] = (byte)'!';
        File.WriteAllBytes(mine, shipped);

        var (_, kept) = SkillLayout.Uninstall(home.Path);

        Assert.Equal([mine], kept);
    }

    private sealed class TempHome : IDisposable
    {
        public TempHome()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "rocket-home-" + Guid.NewGuid().ToString("N"));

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
