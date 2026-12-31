using DiffusionNexus.Studio.Core.Installations;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>What the old app's Installer Manager knows and Studio does not (#166). It is offered until the user has answered, and only read.</summary>
public interface IOldInstallations
{
    /// <summary>Ready to be added; none once the user has answered. Never throws.</summary>
    Task<IReadOnlyList<Installation>> FindAsync();

    /// <summary>The user has answered: they are not offered again.</summary>
    /// <exception cref="InstallationException">That could not be saved.</exception>
    Task SettleAsync();
}
