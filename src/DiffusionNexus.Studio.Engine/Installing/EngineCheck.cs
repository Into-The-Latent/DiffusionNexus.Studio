using System.Globalization;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>Asks this PC whether the engine can be installed on it, and where. Changes nothing.</summary>
internal sealed class EngineCheck
{
    internal const string NoEntry = "This Studio brought no engine along.";
    internal const string NotAFolder = "The engine needs a folder on a drive of this PC.";

    private const string FolderName = "DiffusionNexusEngine";

    // The longest path below it, in Python's packages, has 157 characters (looked at on 2026-12-27), and Python itself stops at 260.
    private const int LongestFolder = 90;

    // The engine without its model, measured on the old app's; and what pip needs on Windows' drive for the packages it loads.
    internal const long EngineBytes = (long)(5.1 * (1L << 30)), PipBytes = 4L << 30;

    private readonly IEngineSdk _sdk;
    private readonly IGraphicsCards _cards;
    private readonly ICaptionModel _model;
    private readonly IFreeSpace _space;
    private readonly string? _preset;
    private readonly string _pipFolder;
    private readonly ILogger _log;
    private CardVerdict? _lastCard;

    public EngineCheck(IEngineSdk sdk, IGraphicsCards cards, ICaptionModel model, IFreeSpace space, ILogger<EngineCheck> logger)
        : this(sdk, cards, model, space, StudioPaths.TestEngineFolder, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), logger)
    {
    }

    /// <param name="preset">Where to propose it; null: on the drive with the most free space.</param>
    /// <param name="pipFolder">Where pip keeps what it loads.</param>
    internal EngineCheck(
        IEngineSdk sdk, IGraphicsCards cards, ICaptionModel model, IFreeSpace space, string? preset, string pipFolder, ILogger<EngineCheck>? logger = null) =>
        (_sdk, _cards, _model, _space, _preset, _pipFolder, _log) = (sdk, cards, model, space, preset, pipFolder, logger ?? NullLogger<EngineCheck>.Instance);

    /// <summary>What <see cref="CardAsync"/> said last; null: nobody has asked.</summary>
    public CardVerdict? LastCard => Volatile.Read(ref _lastCard);

    /// <summary>The card the engine would use, and how many there are.</summary>
    public async Task<(CardVerdict Verdict, int Count)> CardAsync(CancellationToken ct)
    {
        var answer = await _cards.LookAsync(ct).ConfigureAwait(false);
        var verdict = CardVerdict.Of(answer);
        Volatile.Write(ref _lastCard, verdict);
        return (verdict, answer.Nvidia.Count);
    }

    /// <summary>How the engine in a folder is started on this PC. Throws <see cref="EngineProblemException"/> when its card cannot carry it, or does not answer.</summary>
    public async Task<EngineStart> StartAsync(string folder, string inputFolder, CancellationToken ct)
    {
        var (card, count) = await CardAsync(ct).ConfigureAwait(false);
        return card is { Fits: true, Card: { } it }
            ? new EngineStart(EngineFolder.Python(folder), EngineFolder.Comfy(folder), inputFolder, it.Index, count)
            : throw new EngineProblemException(card.Problem!);
    }

    /// <param name="folder">As the user chose it; null: Studio's own proposal.</param>
    public async Task<EngineOffer> OfferAsync(string? folder, CancellationToken ct) =>
        await OfferForAsync(await Task.Run(() => FolderFor(folder), ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    /// <summary>The same for a folder that is settled, also one that holds an engine's parts already.</summary>
    public async Task<EngineOffer> OfferForAsync(string folder, CancellationToken ct)
    {
        var (card, _) = await CardAsync(ct).ConfigureAwait(false);
        var free = _space.FreeBytes(folder);
        var offer = new EngineOffer(card, folder, free, EngineBytes, "", 0, null, NeedsGit: false, NeedsVcRuntime: false, card.Problem);
        if (!card.Fits)
        {
            _log.Info($"This PC cannot run the engine ({card.ProblemInShort})", card.Card is { } it ? $"{it.Name}, driver {it.Driver}" : card.Problem);
            return offer;
        }

        if (await _sdk.EntryAsync(ct).ConfigureAwait(false) is not { } entry) return offer with { Problem = NoEntry };

        // Both look at files or the registry.
        var (needsGit, needsVcRuntime) = await Task.Run(() => (!_sdk.HasGit, _sdk.NeedsVcRuntime), ct).ConfigureAwait(false);
        offer = offer with { NeedsGit = needsGit, NeedsVcRuntime = needsVcRuntime };
        if (ProblemOf(folder) is { } problem) return offer with { Problem = problem };

        var model = await _model.LookAsync(entry, card.Card!.MemoryBytes, folder, ct).ConfigureAwait(false);
        offer = offer with
        {
            ModelName = model.Name, ModelBytes = model.BytesToFetch, ModelIsAt = model.There is { } there ? Path.GetDirectoryName(there.Model) : null,
        };
        return offer with { Problem = model.Problem ?? SpaceProblem(folder, free, offer.ModelBytes) };
    }

    private string? SpaceProblem(string folder, long? free, long modelBytes)
    {
        var (engineDrive, pipDrive) = (DriveSpace.RootOf(Path.Combine(folder, "x")), DriveSpace.RootOf(Path.Combine(_pipFolder, "x")));
        var needed = EngineBytes + modelBytes;
        const string ForPip = "for what Python downloads first";
        if (engineDrive.Equals(pipDrive, StringComparison.OrdinalIgnoreCase))
            return Compare(engineDrive, needed + PipBytes, free, $", {SizeText.Of(PipBytes)} of them {ForPip};");
        return Compare(engineDrive, needed, free, ",") ?? Compare(pipDrive, PipBytes, _space.FreeBytes(_pipFolder), $" there {ForPip},");

        static string? Compare(string drive, long needed, long? free, string what) =>
            free < needed ? $"There is not enough space on {drive.TrimEnd('\\')}. {SizeText.Of(needed)} are needed{what} {SizeText.Of(free)} are free." : null;
    }

    private static string? ProblemOf(string folder)
    {
        // "\\server\share" is no drive: Windows starts programs from there with other rights, and the job that ends the engine would not hold.
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal)) return NotAFolder;
        return folder.Length > LongestFolder
            ? $"The path of this folder is too long for Python's packages. Choose one with at most {LongestFolder.ToString(CultureInfo.InvariantCulture)} characters."
            : null;
    }

    // Never a folder that holds something: all of it would go with the engine one day.
    private string FolderFor(string? chosen)
    {
        if (chosen is null)
        {
            if (_preset is null) return NewIn(BestDrive());
            return IsNoRoom(_preset) ? NewIn(Path.GetDirectoryName(_preset)!) : _preset;
        }

        chosen = chosen.Trim();
        if (ProblemOf(chosen) == NotAFolder) return chosen;

        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(chosen));
        return Path.GetPathRoot(folder) == folder || IsNoRoom(folder) ? NewIn(folder) : folder;
    }

    // The SDK takes a folder named ComfyUI for ComfyUI's own and installs beside it.
    private static bool IsNoRoom(string folder) =>
        EngineFolder.HoldsSomething(folder) || Path.GetFileName(folder).Equals("ComfyUI", StringComparison.OrdinalIgnoreCase);

    private static string NewIn(string parent)
    {
        var folder = Path.Combine(parent, FolderName);
        for (var number = 2; EngineFolder.HoldsSomething(folder); number++) folder = Path.Combine(parent, $"{FolderName}{number.ToString(CultureInfo.InvariantCulture)}");
        return folder;
    }

    private static string BestDrive() =>
        DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).OrderByDescending(d => d.AvailableFreeSpace).Select(d => d.RootDirectory.FullName)
            .FirstOrDefault() ?? Path.GetPathRoot(Environment.SystemDirectory)!;
}
