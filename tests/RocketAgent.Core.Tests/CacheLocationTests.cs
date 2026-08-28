namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2 — where the files live. The root is a made-up string in every test here, so the
/// real <c>%APPDATA%</c> is never read and never written.
/// </summary>
public sealed class CacheLocationTests
{
    private const string Root = @"X:\fake-appdata";

    [Fact]
    public void ProductRootIsTheVendorFolderThenTheProductFolder()
    {
        Assert.Equal(
            Path.Combine(Root, "Igor Zviagintsev", "Rocket Agent"),
            CachePaths.ProductRoot(Root));
    }

    [Fact]
    public void SettingsFileSitsInTheProductRoot()
    {
        Assert.Equal(
            Path.Combine(Root, "Igor Zviagintsev", "Rocket Agent", "settings.ini"),
            CachePaths.SettingsFile(Root));
    }

    /// <summary>One file, shared by both binaries (SPEC §1, §2).</summary>
    [Fact]
    public void DatabaseFileSitsInTheCacheFolder()
    {
        Assert.Equal(
            Path.Combine(Root, "Igor Zviagintsev", "Rocket Agent", "cache", "rocket.db"),
            CachePaths.DatabaseFile(Root));
    }

    [Fact]
    public void LogFileSitsInTheLogsFolder()
    {
        Assert.Equal(
            Path.Combine(Root, "Igor Zviagintsev", "Rocket Agent", "logs", "watcher.log"),
            CachePaths.LogFile(Root));
    }

    /// <summary>
    /// The <c>file_id</c> is a folder of its own, so two attachments with the same name cannot
    /// overwrite each other while the original name stays readable (SPEC §2, §8).
    /// </summary>
    [Fact]
    public void AttachmentPathPutsTheFileIdAboveTheOriginalName()
    {
        Assert.Equal(
            Path.Combine(Root, "Igor Zviagintsev", "Rocket Agent", "cache", "files", "f-7788", "Отчёт.png"),
            CachePaths.AttachmentFile(Root, "f-7788", "Отчёт.png"));
    }

    [Fact]
    public void TwoAttachmentsWithTheSameNameGetDifferentPaths()
    {
        Assert.NotEqual(
            CachePaths.AttachmentFile(Root, "f-1", "отчёт.png"),
            CachePaths.AttachmentFile(Root, "f-2", "отчёт.png"));
    }
}
