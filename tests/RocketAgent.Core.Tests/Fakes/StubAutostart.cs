using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// The service manager of SPEC §2 as a single boolean: registered or not. It is what
/// <c>install</c> and <c>uninstall</c> are checked against, because the exit codes of SPEC §11
/// and the two idempotence rules are decidable without a scheduler.
/// </summary>
internal sealed class StubAutostart : IAutostart
{
    /// <summary>Whether the watcher is registered right now.</summary>
    public bool Installed { get; set; }

    /// <summary>How many times a registration was actually written.</summary>
    public int Registrations { get; private set; }

    /// <summary>How many times one was taken away.</summary>
    public int Removals { get; private set; }

    /// <summary>What the manager refuses with — a scheduler that says no, for instance.</summary>
    public Exception? Failure { get; set; }

    public Task<bool> IsInstalledAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Installed);

    public Task InstallAsync(CancellationToken cancellationToken = default)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        // The idempotence of SPEC §11 lives in the implementation, not here: this stub records
        // what it was told to do, so a second registration is visible rather than swallowed.
        if (!Installed)
        {
            Registrations++;
        }

        Installed = true;
        return Task.CompletedTask;
    }

    public Task UninstallAsync(CancellationToken cancellationToken = default)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        if (Installed)
        {
            Removals++;
        }

        Installed = false;
        return Task.CompletedTask;
    }
}
