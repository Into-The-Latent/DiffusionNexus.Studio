using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>What is new for an installation, and bringing it up to date (#169). The seam the tests of the list replace.</summary>
public interface IInstallationUpdater
{
    /// <summary>What is new; null: nothing.</summary>
    /// <param name="isFetched">It was just updated: nobody has to be asked what is published.</param>
    /// <exception cref="UpdateProblemException">It cannot be told.</exception>
    Task<UpdateFinding?> LookAsync(Installation installation, bool isFetched, CancellationToken cancellationToken);

    /// <param name="agreed">The question of the finding the user has said yes to.</param>
    /// <param name="output">The file for what it writes.</param>
    /// <param name="onStep">What begins now, in fixed words.</param>
    /// <returns>What came of it, as a sentence for the card.</returns>
    /// <exception cref="UpdateProblemException">It did not come to its end, and why.</exception>
    Task<string> UpdateAsync(Installation installation, string? agreed, string output, Action<string> onStep, CancellationToken cancellationToken);
}

public sealed class InstallationUpdater(IStartedPrograms programs) : IInstallationUpdater
{
    public static bool Knows(InstallationKind kind) => kind is InstallationKind.AiToolkit or InstallationKind.ComfyUi;

    /// <summary>The job an update runs in: a Studio that is started meanwhile sees by it that something is still at work.</summary>
    public static string JobOf(string id) => $"{id}.update";

    public Task<UpdateFinding?> LookAsync(Installation installation, bool isFetched, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(installation);
        var tools = new UpdateTools(programs, JobOf(installation.Id), output: null, onStep: null);
        return installation.Kind == InstallationKind.AiToolkit
            ? ToolkitUpdate.LookAsync(installation.Folder, tools, isFetched, cancellationToken)
            : ComfyUpdate.LookAsync(installation.Folder, tools, isFetched, cancellationToken);
    }

    public async Task<string> UpdateAsync(Installation installation, string? agreed, string output, Action<string> onStep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(installation);
        var tools = new UpdateTools(programs, JobOf(installation.Id), output, onStep);
        try
        {
            var said = await (installation.Kind == InstallationKind.AiToolkit
                ? ToolkitUpdate.UpdateAsync(installation.Folder, tools, cancellationToken)
                : ComfyUpdate.UpdateAsync(installation.Folder, agreed, tools, cancellationToken)).ConfigureAwait(false);
            tools.Tell($"{Environment.NewLine}{said}");
            return said;
        }
        catch (UpdateProblemException ex)
        {
            tools.Tell($"{Environment.NewLine}{ex.Message}");
            throw;
        }
        catch (OperationCanceledException)
        {
            tools.Tell($"{Environment.NewLine}It was stopped here.");
            throw;
        }
    }
}
