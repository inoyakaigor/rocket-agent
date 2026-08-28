namespace RocketAgent.Core;

/// <summary>
/// The reader found no usable cache: the file is missing, or its schema version is not the
/// one this build expects. It says so and stops — it never tries to repair the database
/// under itself (SPEC §1).
/// </summary>
public sealed class CacheUnavailableException : Exception
{
    public CacheUnavailableException(string message)
        : base(message)
    {
    }
}
