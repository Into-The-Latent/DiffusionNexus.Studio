namespace DiffusionNexus.Studio.Core.Installations.Updating;

/// <summary>What the files of an installation say about its updates (#169). No program is asked, so it is known without a network, too.</summary>
public static class UpdateState
{
    public static UpdateFinding Unfinished => PythonPackages.Unfinished;

    /// <summary>Its last update has not come to its end: its code or its packages are only partly new.</summary>
    public static bool IsUnfinished(Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        if (RootOf(installation) is not { } root) return false;

        var marks = installation.Kind == InstallationKind.AiToolkit ? PythonPlace.InEnvironment(root)?.Environment : GitFolder.OwnFolderOf(root);
        return GitFolder.IsMoving(root) || marks is not null && File.Exists(Path.Combine(marks, PythonPackages.PendingMark));
    }

    /// <summary>New code is being put in place, or was when that was ended. It takes seconds and must not be ended.</summary>
    public static bool IsPlacingCode(Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        return RootOf(installation) is { } root && GitFolder.IsMoving(root);
    }

    /// <summary>The folder of the Python an update would change, wherever it lies; null: there is none.</summary>
    public static string? PythonFolder(Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        if (RootOf(installation) is not { } root) return null;

        var python = installation.Kind == InstallationKind.AiToolkit ? PythonPlace.InEnvironment(root) : PythonPlace.OfPackage(installation.Folder, root);
        return python is null ? null : python.Environment ?? Path.GetDirectoryName(python.Python);
    }

    private static string? RootOf(Installation installation) =>
        GitFolder.RootOf(installation.Kind switch { InstallationKind.AiToolkit => ToolkitUpdate.Places(installation.Folder), InstallationKind.ComfyUi => ComfyUpdate.Places(installation.Folder), _ => [] });
}
