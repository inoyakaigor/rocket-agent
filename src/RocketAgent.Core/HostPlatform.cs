namespace RocketAgent.Core;

/// <summary>
/// The three systems of SPEC §2, and the list is closed. It exists so the branches the spec
/// allows — the data root, the toast and the autostart — are chosen from one value read once at
/// start, rather than from an <c>OperatingSystem.IsWindows()</c> scattered down the layers.
/// </summary>
public enum HostPlatform
{
    Windows,
    MacOs,
    Linux,
}
