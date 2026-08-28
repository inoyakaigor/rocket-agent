using Microsoft.Data.Sqlite;

namespace RocketAgent.Core;

/// <summary>
/// Case folding done by .NET, not by SQLite. SQLite's own <c>LIKE</c> and <c>lower()</c> are
/// case-insensitive for ASCII only — they equate "CRM" and "crm" but not "Отчёт" and
/// "отчёт" — and the correspondence is almost entirely in Russian, so the built-ins would
/// give a search that works every other time (SPEC §4).
/// </summary>
public static class CacheFunctions
{
    /// <summary>The name the folding function is registered under inside SQLite.</summary>
    public const string FoldName = "rocket_fold";

    /// <summary>
    /// Folds one value the way the search does. Called per row, which costs nothing extra:
    /// a substring <c>LIKE</c> uses no index anyway, so no lower-case column is stored
    /// and the text is not duplicated in the database (SPEC §4).
    /// </summary>
    public static string? Fold(string? value) => value?.ToLowerInvariant();

    /// <summary>
    /// Registers <see cref="Fold"/> on the connection through
    /// <c>Microsoft.Data.Sqlite.CreateFunction</c> (SPEC §4).
    /// </summary>
    public static void Register(SqliteConnection connection) =>
        // Deterministic: the same input always folds to the same output, so SQLite is free to
        // hoist the call out of a loop when it can.
        connection.CreateFunction(FoldName, (string? value) => Fold(value), isDeterministic: true);
}
