namespace RocketAgent.Core;

/// <summary>
/// Where the product is installed to (docs/bugs/15), and whether that place can be written.
///
/// This is <b>not</b> a fourth platform branch — SPEC §2 keeps that list closed at three. It is
/// the first of them, the root, asked a second time: the data root is where the cache lives, and
/// this is where the programs live. Both are computed once from
/// <see cref="HostSystem.Current"/> and passed down as strings, so nothing below knows which
/// system it is on.
/// </summary>
public static class InstallPaths
{
    /// <summary>
    /// The folder the binaries are copied into. A system location on every system, which is the
    /// user's decision: it needs administrator rights and that was accepted knowingly, because a
    /// tool that runs at logon and reads a whole workspace should not sit in a folder any program
    /// can rewrite.
    /// </summary>
    public static string Root(HostPlatform platform) => platform switch
    {
        // %ProgramFiles% rather than the literal path: on a machine with a non-English Windows
        // the folder is called something else, and on a 32-bit process it is a different folder
        // altogether.
        HostPlatform.Windows => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            CachePaths.VendorFolder,
            CachePaths.ProductFolder),

        // The bundle convention of macOS, minus the bundle: these are command-line programs, and
        // an .app with no window would be a lie told to the Finder.
        HostPlatform.MacOs => $"/Applications/{CachePaths.ProductFolder}",

        HostPlatform.Linux => $"/usr/local/lib/{CachePaths.ProductFolder.ToLowerInvariant().Replace(' ', '-')}",

        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "no install root for this system"),
    };

    /// <summary>
    /// Whether this process can write into that folder, answered by <b>writing</b> — a file is
    /// created and removed again.
    ///
    /// Not by asking the system who we are. «Am I an administrator» is a different question from
    /// «may I write here», and it would need its own branch per system —
    /// <c>WindowsPrincipal</c> against <c>uid == 0</c> — which SPEC §2 does not allow. The probe
    /// is one code path on all three and answers the question that actually matters: a folder
    /// can be writable without any elevation, and an elevated process can still fail on a
    /// read-only volume.
    /// </summary>
    public static bool Writable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);

            var probe = Path.Combine(folder, $".rocket-write-probe-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);

            return true;
        }
        catch (Exception refused) when (refused is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
