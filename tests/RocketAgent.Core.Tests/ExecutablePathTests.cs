namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3 — the command in <c>settings.ini</c> is written the way it is typed in a terminal, so
/// the name is resolved the way a shell resolves it.
///
/// The case behind this: <c>cline</c> is installed by npm as three files, and only
/// <c>cline.cmd</c> can be started. <c>CreateProcess</c> appends no extension of its own, so it
/// found the extensionless shell script beside it and refused — a command that works in the
/// shell failed in the client, and the rule that would have made it work is one nobody can guess.
///
/// <c>PATH</c> and <c>PATHEXT</c> are passed in rather than set: the environment is process-wide
/// and this suite runs in parallel.
/// </summary>
public sealed class ExecutablePathTests
{
    private const string Windows = ".COM;.EXE;.BAT;.CMD";

    /// <summary>The measured case, as a test: the runnable file wins over the one beside it.</summary>
    [Fact]
    public void AnExtensionFromPathExtensionsWinsOverTheBareNameBesideIt()
    {
        using var folder = new TempFolder("cline", "cline.cmd");

        // Case-insensitively: the extension carries the casing of PATHEXT, and on the one
        // system that has PATHEXT a file name's case does not decide anything.
        Assert.Equal(
            Path.Combine(folder.Path, "cline.cmd"),
            ExecutablePath.Resolve("cline", folder.Path, Windows),
            ignoreCase: true);
    }

    /// <summary>
    /// And the order of <c>PATHEXT</c> is the order tried: a name with several matches resolves
    /// to the one the shell would take, not to whichever the file system lists first.
    /// </summary>
    [Fact]
    public void TheFirstExtensionOfPathExtensionsWins()
    {
        using var folder = new TempFolder("tool.cmd", "tool.exe");

        Assert.Equal(
            Path.Combine(folder.Path, "tool.exe"),
            ExecutablePath.Resolve("tool", folder.Path, Windows),
            ignoreCase: true);
    }

    /// <summary>
    /// A name that already carries an extension is an answer on its own — looking for
    /// <c>cline.cmd.exe</c> first would find nothing and fall through to a slower path for no
    /// reason.
    /// </summary>
    [Fact]
    public void ANameWithItsOwnExtensionResolvesToThatFile()
    {
        using var folder = new TempFolder("cline.cmd");

        Assert.Equal(
            Path.Combine(folder.Path, "cline.cmd"),
            ExecutablePath.Resolve("cline.cmd", folder.Path, Windows));
    }

    /// <summary>
    /// With no <c>PATHEXT</c> — every system but Windows — the bare name on <c>PATH</c> is the
    /// only candidate, which is what an exec does there. This is why the resolution needs no
    /// platform branch of its own (SPEC §2 keeps that list closed at three).
    /// </summary>
    [Fact]
    public void WithoutPathExtensionsTheBareNameIsTheAnswer()
    {
        using var folder = new TempFolder("cline");

        Assert.Equal(
            Path.Combine(folder.Path, "cline"),
            ExecutablePath.Resolve("cline", folder.Path, pathExtensions: null));
    }

    /// <summary>
    /// Nothing on <c>PATH</c> comes back unchanged rather than as a refusal: the caller is about
    /// to start it, and the operating system's own failure names the missing program better than
    /// a guess made here.
    /// </summary>
    [Fact]
    public void AnUnknownNameComesBackUnchanged()
    {
        using var folder = new TempFolder();

        Assert.Equal("cline", ExecutablePath.Resolve("cline", folder.Path, Windows));
    }

    /// <summary>
    /// A path is already an answer and is left alone. Looking for a relative path on <c>PATH</c>
    /// would be looking for the wrong thing: it is relative to the working directory (SPEC §3).
    /// </summary>
    [Theory]
    [InlineData("./tools/cline")]
    [InlineData("tools/cline")]
    public void APathIsLeftAsItWasWritten(string written)
    {
        using var folder = new TempFolder("cline.cmd");

        Assert.Equal(written, ExecutablePath.Resolve(written, folder.Path, Windows));
    }

    /// <summary>The directories of <c>PATH</c> are tried in order, like the shell does.</summary>
    [Fact]
    public void TheFirstDirectoryOfPathWins()
    {
        using var first = new TempFolder("tool.exe");
        using var second = new TempFolder("tool.exe");

        Assert.Equal(
            Path.Combine(first.Path, "tool.exe"),
            ExecutablePath.Resolve("tool", $"{first.Path}{Path.PathSeparator}{second.Path}", Windows),
            ignoreCase: true);
    }

    /// <summary>A folder holding the named files, gone at the end of the test.</summary>
    private sealed class TempFolder : IDisposable
    {
        public TempFolder(params string[] files)
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "rocket-exec-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(Path);

            foreach (var file in files)
            {
                File.WriteAllText(System.IO.Path.Combine(Path, file), string.Empty);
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
