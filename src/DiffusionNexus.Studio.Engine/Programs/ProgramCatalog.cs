using System.Globalization;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Machine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <summary>The programs of the catalog, and the look at this PC before one is installed.</summary>
/// <param name="pipFolder">Where pip and uv keep what they load.</param>
/// <param name="bestPlace">The folder a program is proposed in when there is none to put it beside.</param>
internal sealed class ProgramCatalog(IProgramSdk sdk, IGraphicsCards cards, IFreeSpace space, string pipFolder, Func<string> bestPlace, ILogger<ProgramCatalog>? logger = null) : IProgramCatalog
{
    internal const string NotAFolder = "It needs a folder on a drive of this PC.";

    // Beside the folder of the program itself: the home of an AI-Toolkit from the installer, and ComfyUI's own package.
    private static readonly string[] OfAHome = ["Start-AI-Toolkit.bat", "run_nvidia_gpu.bat", "run_cpu.bat", "python_embeded", "python_embedded", EngineNote.FileName];

    private readonly ILogger _log = logger ?? NullLogger<ProgramCatalog>.Instance;

    public async Task<IReadOnlyList<InstallableProgram>> ListAsync(CancellationToken ct = default)
    {
        try
        {
            return [.. (await sdk.ProgramsAsync(ct).ConfigureAwait(false)).Select(Of)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("The list of programs could not be read.", ex);
            return [];
        }
    }

    private static InstallableProgram Of(ProgramEntry entry) => new(entry.Configuration.Id, entry.Kind.Kind, entry.Kind.Name, entry.Kind.Short, entry.Kind.About, entry.Kind.Bytes);

    public async Task<ProgramOffer?> OfferAsync(Guid id, string? folder, IReadOnlyList<string> beside, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(beside);

        if ((await sdk.ProgramsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Configuration.Id == id) is not { } entry) return null;

        var kind = entry.Kind;
        var (home, free, problem, missing) = await Task.Run(() =>
        {
            var found = folder is null ? Propose(beside, kind.FolderName) : FolderFor(folder, kind, beside);
            if (found is null) return (folder!.Trim(), null, NotAFolder, new List<string>());

            var bytes = space.FreeBytes(found);
            return (found, bytes, WhyNot(found) ?? Room.TooLong(found, kind.Repository) ?? Room.NoSpace(space, found, bytes, kind.Bytes, pipFolder), Missing(kind));
        }, ct).ConfigureAwait(false);

        var python = entry.Configuration.Python.PythonVersion;
        if (kind.NeedsOwnPython && !await sdk.HasPythonAsync(python, ct).ConfigureAwait(false)) missing.Add($"Python {python}");

        var (warning, asks) = Judge(await cards.LookAsync(ct).ConfigureAwait(false), entry);
        return new ProgramOffer(Of(entry), home, problem == NotAFolder ? home : Path.Combine(home, kind.Repository), free, missing, warning, asks, problem);
    }

    private List<string> Missing(ProgramKind kind)
    {
        List<string> missing = [];
        if (!sdk.HasGit) missing.Add("Git");
        if (kind.NeedsNode && !sdk.HasNode) missing.Add("Node.js");
        if (kind.NeedsVcRuntime && sdk.NeedsVcRuntime) missing.Add("Microsoft's Visual C++ runtime");
        return missing;
    }

    // ---------- where ----------

    private string Propose(IReadOnlyList<string> beside, string name) => NewIn(beside.Select(PlaceOf).FirstOrDefault(p => p is not null) ?? bestPlace(), name, beside);

    /// <summary>The folder a program that is here lies in; null: it is gone, or no drive's.</summary>
    private static string? PlaceOf(string folder)
    {
        if (!Room.IsOnADrive(folder)) return null;

        var place = Above(Path.TrimEndingDirectorySeparator(folder)) is { } above ? OutOfPrograms(above) : null;
        if (place is null || !Directory.Exists(place)) return null;

        return Path.GetPathRoot(place) == place ? Path.Combine(place, "AI") : place;
    }

    /// <summary>The user's own choice, when it is free; else a new folder in it. Null: it is no folder of a drive.</summary>
    private static string? FolderFor(string chosen, ProgramKind kind, IReadOnlyList<string> beside)
    {
        chosen = chosen.Trim();
        if (!Room.IsOnADrive(chosen) || chosen.Split('\\', '/').Any(DatasetNames.IsWindowsOwn)) return null;

        var folder = OutOfPrograms(Path.TrimEndingDirectorySeparator(Path.GetFullPath(chosen)), beside);

        var isNoHome = Path.GetPathRoot(folder) == folder || IsTaken(folder, beside) || Path.GetFileName(folder).Equals(kind.Repository, StringComparison.OrdinalIgnoreCase);
        return isNoHome ? NewIn(folder, kind.FolderName, beside) : folder;
    }

    private static string? Above(string folder) => Path.GetDirectoryName(folder);

    /// <summary>Why nothing can be installed there, before anybody tries. Null: nothing speaks against it.</summary>
    private static string? WhyNot(string folder)
    {
        if (Path.GetPathRoot(folder) is { } root && !Directory.Exists(root)) return $"There is no drive {root.TrimEnd('\\')} right now. Choose a folder on another one.";

        for (var at = folder; at is not null; at = Above(at))
        {
            if (File.Exists(at)) return $"{at} is a file. Choose a folder.";

            // Taken away later, only the link would go, and all of the program would stay.
            if (at == folder && new DirectoryInfo(at).LinkTarget is { } target) return $"This folder is a link. Choose the folder it leads to: {target}";
            if (OfWindows.Any(w => FolderPaths.Same(w, at)) || Path.GetFileName(at).Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) return "Windows protects this folder, and a program in it could not change its own files. Choose another one.";
        }

        return null;
    }

    private static readonly string[] OfWindows =
    [
        .. new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(Environment.GetFolderPath).Where(f => f.Length > 0)
    ];

    /// <summary>Nothing is installed into another program's folder, however deep: who deletes that one would delete this one too.</summary>
    private static string OutOfPrograms(string folder, IReadOnlyList<string>? beside = null)
    {
        var found = folder;
        for (var at = folder; Above(at) is { } above; at = above)
        {
            if (IsAProgram(at) || beside is not null && beside.Any(b => FolderPaths.Same(b, at))) found = above;
        }

        return found;
    }

    private static bool IsAProgram(string folder) => InstallationFolder.IsProgram(folder) || OfAHome.Any(n => Path.Exists(Path.Combine(folder, n)));

    private static string NewIn(string place, string name, IReadOnlyList<string> beside)
    {
        var folder = Path.Combine(place, name);
        for (var number = 2; IsTaken(folder, beside); number++) folder = Path.Combine(place, $"{name}-{number.ToString(CultureInfo.InvariantCulture)}");
        return folder;
    }

    private static bool IsTaken(string folder, IReadOnlyList<string> beside)
    {
        // One that waits for its turn has no folder yet.
        if (beside.Any(b => FolderPaths.Same(b, folder))) return true;

        try
        {
            return File.Exists(folder) || EngineFolder.HoldsSomething(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // ---------- the card ----------

    private static (string? Warning, bool AsksForProcessor) Judge(CardAnswer answer, ProgramEntry entry)
    {
        var name = entry.Kind.Name;
        var canDoWithout = entry.Kind.Kind == InstallationKind.ComfyUi;
        const string Slow = "can work with the processor alone, which is very slow.";

        if (answer.DriverMissing) return ($"The driver of the NVIDIA graphics card does not answer. Install NVIDIA's driver first, or {name} will not work.", canDoWithout);
        if (answer.Nvidia.Count == 0)
            return ($"This PC has no NVIDIA graphics card. {(canDoWithout ? $"{name} {Slow}" : $"{name} needs one: it can be installed, but it will hardly work.")}", canDoWithout);

        // Only for this CUDA did somebody look up which cards and drivers it takes.
        if (entry.Configuration.Torch.CudaVersion != CardVerdict.Cuda) return (null, false);

        var card = answer.Nvidia.OrderByDescending(c => c.Compute >= CardVerdict.Compute).ThenByDescending(c => c.MemoryBytes).First();
        if (card.Compute < CardVerdict.Compute)
            return ($"The {card.Name} is too old for the PyTorch that {name} gets. {(canDoWithout ? $"It {Slow}" : "It can be installed, but it will hardly work.")}", canDoWithout);

        return CardVerdict.HasOldDriver(card)
            ? ($"The graphics card's driver ({card.Driver}) is too old for the PyTorch that {name} gets. Install driver {CardVerdict.Driver} or newer before you start it.", false)
            : (null, false);
    }
}
