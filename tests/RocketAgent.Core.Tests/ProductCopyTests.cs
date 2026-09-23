namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/15 — the file half of an installation: the built programs moved out of the folder
/// they were compiled in.
///
/// Why it exists at all: «где собираю» and «что работает» were the same folder. Claude Desktop
/// holds rocket-reader open, so a rebuild on top of it fails, and one rebuild left the binary
/// without its runtimeconfig.json — present, startable, broken.
/// </summary>
public sealed class ProductCopyTests
{
    /// <summary>
    /// A .NET program is not one file. Copying a chosen list is what leaves an executable
    /// without the JSON beside it that tells the runtime how to start it.
    /// </summary>
    [Fact]
    public void EverythingInTheFolderIsCopiedAndNotAChosenList()
    {
        using var from = new TempFolder("rocket-watcher.exe", "rocket-reader.exe",
            "RocketAgent.Core.dll", "rocket-watcher.runtimeconfig.json", "rocket-reader.deps.json");
        using var to = new TempFolder();

        ProductCopy.Copy(from.Path, to.Path);

        Assert.Equal(
            Directory.GetFiles(from.Path).Select(Path.GetFileName).Order(),
            Directory.GetFiles(to.Path).Select(Path.GetFileName).Order());
    }

    /// <summary>
    /// A folder that is not a build of this product is a refusal naming what is missing —
    /// otherwise the answer is an installation of whatever happened to be in that folder.
    /// </summary>
    [Fact]
    public void AFolderWithoutOurProgramsIsRefused()
    {
        using var from = new TempFolder("notes.txt");
        using var to = new TempFolder();

        var refusal = Assert.Throws<InvalidOperationException>(
            () => ProductCopy.Copy(from.Path, to.Path));

        Assert.Contains("rocket-watcher", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The extension Windows gives an executable is not worth a platform branch (SPEC §2): both
    /// spellings are tried and whichever is there wins, which is one code path on three systems.
    /// </summary>
    [Fact]
    public void AProgramIsFoundWithOrWithoutTheWindowsExtension()
    {
        using var bare = new TempFolder("rocket-watcher");
        using var exe = new TempFolder("rocket-watcher.exe");

        Assert.NotNull(ProductCopy.Find(bare.Path, "rocket-watcher"));
        Assert.NotNull(ProductCopy.Find(exe.Path, "rocket-watcher"));
        Assert.Null(ProductCopy.Find(bare.Path, "rocket-reader"));
    }

    /// <summary>
    /// A file held open by a running program stops the whole copy before a single byte is
    /// written. Half an installation is two versions of the product at once, and the program
    /// holding that file is the one a person is about to run.
    /// </summary>
    [Fact]
    public void AFileHeldOpenAtTheTargetStopsTheCopyBeforeItStarts()
    {
        using var from = new TempFolder("rocket-watcher.exe", "rocket-reader.exe", "shared.dll");
        using var to = new TempFolder("rocket-watcher.exe", "rocket-reader.exe", "shared.dll");

        using (var held = new FileStream(
            Path.Combine(to.Path, "rocket-reader.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var refusal = Assert.Throws<InvalidOperationException>(
                () => ProductCopy.Copy(from.Path, to.Path));

            Assert.Contains("rocket-reader", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("close it", refusal.Message, StringComparison.Ordinal);
        }

        // And nothing was written on the way to that refusal: every target file still holds what
        // it held before.
        Assert.All(
            Directory.GetFiles(to.Path),
            file => Assert.Equal(TempFolder.Marker, File.ReadAllText(file)));
    }

    /// <summary>
    /// The install root is the data root asked a second time (SPEC §2), not a fourth platform
    /// branch — so every system has one and an unknown system is a refusal.
    /// </summary>
    [Theory]
    [InlineData(HostPlatform.Windows)]
    [InlineData(HostPlatform.MacOs)]
    [InlineData(HostPlatform.Linux)]
    public void EverySystemHasAnInstallRoot(HostPlatform platform)
    {
        Assert.NotEmpty(InstallPaths.Root(platform));
    }

    /// <summary>
    /// Whether we may write is answered by writing, not by asking the system who we are: the
    /// role question would need its own branch per system, and it answers a different question.
    /// </summary>
    [Fact]
    public void WritableIsAnsweredByWriting()
    {
        using var folder = new TempFolder();

        Assert.True(InstallPaths.Writable(folder.Path));
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    /// <summary>A folder holding the named files, gone at the end of the test.</summary>
    private sealed class TempFolder : IDisposable
    {
        /// <summary>What every file starts with, so a test can tell an untouched file from a copy.</summary>
        public const string Marker = "before";

        public TempFolder(params string[] files)
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "rocket-copy-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(Path);

            foreach (var file in files)
            {
                File.WriteAllText(System.IO.Path.Combine(Path, file), Marker);
            }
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
