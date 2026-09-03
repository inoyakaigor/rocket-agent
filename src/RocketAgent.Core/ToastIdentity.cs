namespace RocketAgent.Core;

/// <summary>
/// Who the Windows toast is signed by (SPEC §2). Windows shows a toast under an AUMID and finds
/// the AUMID through a Start-Menu shortcut: without the shortcut it signs the toast with somebody
/// else's name or does not show it at all. So the same string is needed in two places — by the
/// toast and by <c>install</c> — and it is written once here.
/// </summary>
public static class ToastIdentity
{
    /// <summary>The registered AUMID the toast is shown under.</summary>
    public const string Aumid = "IgorZviagintsev.RocketAgent";

    /// <summary>The Start-Menu shortcut that carries <see cref="Aumid"/>, created by <c>install</c>.</summary>
    public const string ShortcutFileName = "Rocket Agent.lnk";
}
