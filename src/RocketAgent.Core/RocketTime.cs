using System.Globalization;

namespace RocketAgent.Core;

/// <summary>
/// The single time format of the whole client: <c>yyyy-MM-ddTHH:mm:ss.fffZ</c>, UTC (SPEC §4).
/// String comparison of timestamps is only correct while every stored and every sent
/// value goes through here.
/// </summary>
public static class RocketTime
{
    /// <summary>SPEC §4: all time fields are this exact shape.</summary>
    public const string Format = "yyyy-MM-ddTHH:mm:ss.fffZ";

    /// <summary>
    /// Renders an instant as the ISO-8601 string the server and the cache both expect.
    /// Used for <c>oldest</c>/<c>latest</c> (SPEC §5, §12.1) and for every stored timestamp.
    /// </summary>
    public static string ToIso(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>Parses a server timestamp into an instant, normalising it to UTC.</summary>
    public static DateTimeOffset ParseIso(string value) =>
        DateTimeOffset.Parse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    /// <summary>
    /// Whole milliseconds since the Unix epoch — the only unit the <c>next</c>/<c>previous</c>
    /// cursors accept (SPEC §4, §6).
    /// </summary>
    public static long ToUnixMs(DateTimeOffset value) => value.ToUnixTimeMilliseconds();

    /// <summary>Inverse of <see cref="ToUnixMs"/>.</summary>
    public static DateTimeOffset FromUnixMs(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
}
