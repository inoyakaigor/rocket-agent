using System.Reflection;
using System.Security.Cryptography;

namespace RocketAgent.Core;

/// <summary>
/// The skills, laid out where every session can see them (docs/bugs/15, docs/bugs/19).
///
/// They live in the project's own <c>.claude/skills/</c>, which means they exist only for a
/// session opened in that folder — and the sessions that need them are opened in the user's work
/// folder. Measured twice: a session asked to read «описание задачи и чат по ней» never touched
/// Rocket.Chat, and a second one, asked about a notification «в чате», went to GitLab and then
/// asked the person which messenger they meant. <c>rocket-digest</c> is written for exactly
/// those questions and was simply not there.
///
/// They travel inside the binary for the same reason the pictures and the settings template do
/// (§2): a skill read out of the source tree is one the developer has and the installer's user
/// does not.
/// </summary>
public static class SkillLayout
{
    /// <summary>
    /// The skills this product ships, by folder name. The resource of each is that name under
    /// <c>assets.skills</c>, spelled out in the project file so that moving the folder cannot
    /// rename them in silence.
    /// </summary>
    public static IReadOnlyList<string> Names { get; } = ["rocket-digest", "rocket-runs", "rocket-triage"];

    /// <summary>Where a person's own skills live, on every system: <c>~/.claude/skills</c>.</summary>
    public static string FolderUnder(string home) => Path.Combine(home, ".claude", "skills");

    /// <summary>
    /// Writes every skill that is not there yet and answers with the ones it wrote.
    ///
    /// **A file that is already there is left alone**, the same rule as <c>settings.ini</c>: a
    /// person may have adjusted a skill to their own habits, and an installer that repaired that
    /// back to the shipped text would be taking work away.
    /// </summary>
    public static IReadOnlyList<string> Install(string home)
    {
        var written = new List<string>();

        foreach (var name in Names)
        {
            var path = Path.Combine(FolderUnder(home), name, "SKILL.md");

            if (File.Exists(path))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Shipped(name));
            written.Add(path);
        }

        return written;
    }

    /// <summary>
    /// Takes the skills away again, and answers with what it removed and what it kept.
    ///
    /// Kept means changed: a file that no longer matches the shipped one is the person's, and
    /// deleting it would be the uninstaller throwing away something it did not write. Everything
    /// else goes, because a skill left behind calls a binary that is no longer installed.
    /// </summary>
    public static (IReadOnlyList<string> Removed, IReadOnlyList<string> Kept) Uninstall(string home)
    {
        var removed = new List<string>();
        var kept = new List<string>();

        foreach (var name in Names)
        {
            var path = Path.Combine(FolderUnder(home), name, "SKILL.md");

            if (!File.Exists(path))
            {
                continue;
            }

            if (!Same(File.ReadAllBytes(path), Shipped(name)))
            {
                kept.Add(path);
                continue;
            }

            File.Delete(path);
            removed.Add(path);

            // The folder was ours and is empty now. Left behind it would be a skill directory
            // with no skill in it, which reads as a broken install rather than as none.
            var folder = Path.GetDirectoryName(path)!;

            if (Directory.GetFileSystemEntries(folder).Length == 0)
            {
                Directory.Delete(folder);
            }
        }

        return (removed, kept);
    }

    /// <summary>The skill as this build ships it.</summary>
    /// <exception cref="CacheUnavailableException">
    /// Not embedded — a mistake in the project file, and one that has to read as one.
    /// </exception>
    public static byte[] Shipped(string name)
    {
        var resource = $"RocketAgent.Core.assets.skills.{name}.SKILL.md";

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new CacheUnavailableException(
                $"the skill '{resource}' is not embedded in this build of "
                + $"{typeof(SkillLayout).Assembly.GetName().Name}, so there is nothing to lay out");

        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);

        return bytes.ToArray();
    }

    /// <summary>
    /// Whether the file on disk is still the one we wrote. Compared by content and not by
    /// length: a skill edited in place is usually edited by a line or two, and two files of the
    /// same size saying different things is exactly the case this has to catch.
    /// </summary>
    private static bool Same(byte[] disk, byte[] shipped) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(disk), SHA256.HashData(shipped));
}
