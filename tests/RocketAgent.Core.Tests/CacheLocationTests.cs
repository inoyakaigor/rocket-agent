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

    /// <summary>
    /// SPEC §2: the toast icon sits beside <c>settings.ini</c>, in the product root itself.
    /// It is extracted out of the binary once and there is no server to ask for it again, so it
    /// is not cache and must not live where cache lives.
    /// </summary>
    [Fact]
    public void IconFileSitsInTheProductRootBesideTheSettings()
    {
        Assert.Equal(
            Path.Combine(Root, "Igor Zviagintsev", "Rocket Agent", "icon.png"),
            CachePaths.IconFile(Root));
    }

    /// <summary>
    /// The same rule from the side that would break. Everything under <c>cache/</c> is
    /// re-fetchable, which is what makes deleting that folder a supported way out of a corrupt
    /// database; an icon in there would be deleted with it and never come back, and every toast
    /// afterwards would silently lose its picture.
    /// </summary>
    [Fact]
    public void IconFileIsNotUnderTheCacheFolder()
    {
        Assert.DoesNotContain(
            Path.Combine("Rocket Agent", "cache"),
            CachePaths.IconFile(Root),
            StringComparison.Ordinal);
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
