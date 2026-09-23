using System.Reflection;

namespace RocketAgent.Core;

/// <summary>
/// The <c>settings.ini</c> an installation writes when there is none (SPEC §3, docs/bugs/15).
///
/// It exists because a key that lives only in the code is a trap. Measured twice in one day:
/// <c>notify_max_age_minutes</c> was written in the spec, absent from the live file and missing
/// from the parser, so the freshness threshold that fixed one bug ran on a default nobody had
/// chosen; and <c>experimental_auto_triage</c> follows the build configuration, so an installed
/// Release watcher would have stopped raising agents without a word. A file that carries every
/// key says what it controls.
///
/// The template travels inside the binary for the same reason the pictures do (§2): a
/// single-file publish has no folder beside the executable, so a file read from the source tree
/// is one the developer has and the installer's user does not.
/// </summary>
public static class SettingsTemplate
{
    /// <summary>
    /// The resource as <c>RocketAgent.Core.csproj</c> names it, spelled out there so that moving
    /// <c>assets\</c> cannot rename it silently.
    /// </summary>
    public const string ResourceName = "RocketAgent.Core.assets.settings-template.ini";

    /// <summary>
    /// Writes the template at <paramref name="path"/> and answers <see langword="true"/>, or
    /// answers <see langword="false"/> because a file is already there.
    ///
    /// **An existing file is never touched, whatever is in it.** It holds the token, and it
    /// holds whatever the person has since decided — this is the one file in the product that a
    /// human owns outright. That is also why the rule is «exists», not «differs from the
    /// template»: a comparison would make every edit look like damage to be repaired.
    /// </summary>
    public static bool WriteIfAbsent(string path)
    {
        if (File.Exists(path))
        {
            return false;
        }

        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new CacheUnavailableException(
                $"the settings template '{ResourceName}' is not embedded in this build of "
                + $"{typeof(SettingsTemplate).Assembly.GetName().Name}, so there is nothing to write");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written beside the target and moved into place: a write that dies halfway would
        // otherwise leave half a settings file, which the client would read as a whole one.
        var staging = path + ".new";

        try
        {
            using (var file = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                resource.CopyTo(file);
            }

            // Not overwrite: between the check above and here somebody may have written a real
            // file, and this method promises never to replace one.
            File.Move(staging, path);
        }
        catch (IOException)
        {
            SafeDelete(staging);
            return false;
        }
        catch
        {
            SafeDelete(staging);
            throw;
        }

        return true;
    }

    private static void SafeDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
