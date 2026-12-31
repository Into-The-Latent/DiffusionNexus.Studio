using DiffusionNexus.Studio.Core.Installations;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <param name="Installation">Ready to be added.</param>
/// <param name="IsOtherScript">What the old app started it with cannot be found, so it is another one now.</param>
/// <param name="IsWithoutScript">Nobody can tell what starts it: the user says so later.</param>
public sealed record OldInstallation(Installation Installation, bool IsOtherScript = false, bool IsWithoutScript = false);

/// <summary>What the old app's Installer Manager knows and Studio does not (#166). It is offered until the user has answered, and only read.</summary>
public interface IOldInstallations
{
    /// <summary>None once the user has answered. Never throws.</summary>
    Task<IReadOnlyList<OldInstallation>> FindAsync();

    /// <summary>The user has answered: they are not offered again.</summary>
    /// <exception cref="InstallationException">That could not be saved.</exception>
    Task SettleAsync();
}
