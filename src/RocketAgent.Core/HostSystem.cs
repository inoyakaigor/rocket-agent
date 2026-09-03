namespace RocketAgent.Core;

/// <summary>
/// Which of the three systems of SPEC §2 this process runs on. Asked once, at the composition
/// root, and then only passed along: no layer below reads an environment variable or knows what
/// it runs on, or the platform branching would spread and the tests would stop being
/// deterministic (SPEC §2).
/// </summary>
public static class HostSystem
{
    /// <summary>
    /// The running system. A fourth one is a refusal and not a default: the list of SPEC §2 is
    /// closed, and quietly picking, say, the Linux toast on an unknown system would be a client
    /// that looks installed and shows nothing.
    /// </summary>
    public static HostPlatform Current =>
        OperatingSystem.IsWindows()
            ? HostPlatform.Windows
            : OperatingSystem.IsMacOS()
                ? HostPlatform.MacOs
                : OperatingSystem.IsLinux()
                    ? HostPlatform.Linux
                    : throw new PlatformNotSupportedException(
                        "SPEC §2 knows Windows, macOS and Linux, and this is none of them");
}
