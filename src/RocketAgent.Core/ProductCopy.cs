namespace RocketAgent.Core;

/// <summary>
/// The file half of the installation (docs/bugs/15): the built programs moved out of wherever
/// they were compiled and into the place they are meant to run from.
///
/// It exists because «где собираю» and «что работает» were the same folder, and that cost real
/// time: Claude Desktop holds <c>rocket-reader</c> open, so rebuilding on top of it fails, and
/// one rebuild left the binary without its <c>runtimeconfig.json</c> — present, startable,
/// broken.
/// </summary>
public static class ProductCopy
{
    /// <summary>
    /// The two programs an installation must contain. Named without an extension, because the
    /// one Windows adds is not a platform branch worth having: <see cref="Find"/> tries both
    /// spellings and takes whichever is there, which is one code path on all three systems.
    /// </summary>
    public static IReadOnlyList<string> Programs { get; } = ["rocket-watcher", "rocket-reader"];

    /// <summary>
    /// Copies everything in <paramref name="from"/> into <paramref name="to"/>, and answers with
    /// the files it wrote.
    ///
    /// Everything and not a chosen list: a .NET program is its executable, its assemblies, its
    /// <c>runtimeconfig.json</c> and its <c>deps.json</c>, and a copy that picks favourites is
    /// the half-installed binary this bug already produced once.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The source is not a build of this product, or a file at the target is held open by a
    /// running program. Both are refusals with a sentence naming what to do, because both are
    /// things a person can fix and neither is visible from a stack trace.
    /// </exception>
    public static IReadOnlyList<string> Copy(string from, string to)
    {
        foreach (var program in Programs)
        {
            if (Find(from, program) is null)
            {
                throw new InvalidOperationException(
                    $"'{from}' does not look like a build of this product: no {program} in it");
            }
        }

        // Checked before a single file is written: a copy that fails halfway leaves an
        // installation made of two versions, and the program that is running is the one this
        // check is about.
        foreach (var locked in Locked(from, to))
        {
            throw new InvalidOperationException(
                $"'{locked}' is open in another program — close it and run this again");
        }

        Directory.CreateDirectory(to);
        var written = new List<string>();

        foreach (var file in Directory.GetFiles(from))
        {
            var target = Path.Combine(to, Path.GetFileName(file));
            File.Copy(file, target, overwrite: true);
            written.Add(target);
        }

        return written;
    }

    /// <summary>
    /// The program under that name, with the extension this system gives it or without one.
    /// <c>null</c> when it is not there at all.
    /// </summary>
    public static string? Find(string folder, string program)
    {
        foreach (var name in new[] { program, program + ".exe" })
        {
            var path = Path.Combine(folder, name);

            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// Files at the target that are open in another process. Asked by opening each for writing:
    /// there is no portable way to ask who holds a file, and the answer that matters is whether
    /// we can replace it.
    /// </summary>
    private static IEnumerable<string> Locked(string from, string to)
    {
        if (!Directory.Exists(to))
        {
            yield break;
        }

        foreach (var file in Directory.GetFiles(from))
        {
            var target = Path.Combine(to, Path.GetFileName(file));

            if (!File.Exists(target))
            {
                continue;
            }

            var free = true;

            try
            {
                using var held = new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.None);
            }
            catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
            {
                free = false;
            }

            if (!free)
            {
                yield return target;
            }
        }
    }
}
