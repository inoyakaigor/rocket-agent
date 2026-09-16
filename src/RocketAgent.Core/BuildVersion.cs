using System.Reflection;

namespace RocketAgent.Core;

/// <summary>
/// Which build is running — the moment it was made, as <c>26.09.16.1359</c>, plus the commit it
/// came from (<c>Directory.Build.props</c>).
///
/// It exists because nothing else answered that question. The MCP server was launching a
/// Release binary built two days earlier, so a fix verified on the CLI kept failing in the app
/// and the code was searched for a reason that was not in it. A line in the log at startup is
/// what turns that into one glance.
/// </summary>
public static class BuildVersion
{
    /// <summary>
    /// <c>26.09.16.1400+75f01d5…</c> on a Release build. A Debug build is deliberately not
    /// stamped — it changes several times a minute — and says so.
    /// </summary>
    public static string Current { get; } =
        Assembly.GetEntryAssembly()
            ?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion is { } stamped && !stamped.StartsWith("1.0.0", StringComparison.Ordinal)
            ? stamped
            : "unversioned (debug build)";
}
