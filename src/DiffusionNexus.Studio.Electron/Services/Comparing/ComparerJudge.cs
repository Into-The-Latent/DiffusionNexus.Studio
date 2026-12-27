using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Comparing;

/// <summary>What SFW mode makes of a picture. The higher one decides about a pair.</summary>
internal enum ComparerVerdict
{
    Safe,

    /// <summary>Nobody has checked it: blurred until the user wants to see it.</summary>
    NotChecked,

    /// <summary>The library has not said yet: not shown.</summary>
    NotAnswered,

    Nsfw
}

/// <summary>
/// Whether a picture is NSFW, by the rules that exist (#113): a dataset's picture follows the mark of its version, any other the Gallery's
/// rule. A file below the folder of an NSFW version is NSFW, however it got into the comparer, and stays so when the dataset is deleted or renamed
/// while its pictures are open. Remembers folders: one thread at a time.
/// </summary>
internal sealed class ComparerJudge
{
    private readonly Dictionary<string, (string Dataset, DatasetVersion Version)> _versions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _nsfwFolders = new(StringComparer.OrdinalIgnoreCase);

    // Only what lies directly in them: a version below has a mark of its own.
    private readonly HashSet<string> _nsfwRoots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Folder> _folders = new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct Folder(string Place, bool IsNsfw, bool IsSafeVersion);

    /// <param name="earlier">What was known before these datasets: an NSFW folder that none of them has any more is still one.</param>
    public ComparerJudge(IReadOnlyList<Dataset> datasets, ComparerJudge? earlier = null)
    {
        ArgumentNullException.ThrowIfNull(datasets);

        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dataset in datasets)
        {
            listed.Add(Clean(dataset.Folder));
            foreach (var version in dataset.Versions)
            {
                _versions[Clean(version.Folder)] = (dataset.Name, version);
                if (version.IsNsfw) _nsfwFolders.Add(Clean(version.Folder));
            }

            // Its versions cannot be read: its settings decide about everything in it.
            if (dataset.Versions.Count == 0 && dataset.IsNsfw) _nsfwFolders.Add(Clean(dataset.Folder));

            // It is called like the dataset, and before there were versions the pictures lay here.
            else if (dataset.IsNsfw && !_versions.ContainsKey(Clean(dataset.Folder))) _nsfwRoots.Add(Clean(dataset.Folder));
        }

        if (earlier is null) return;

        _nsfwFolders.UnionWith(earlier._nsfwFolders.Where(IsGone));
        _nsfwRoots.UnionWith(earlier._nsfwRoots.Where(IsGone));

        bool IsGone(string folder) => !_versions.ContainsKey(folder) && !listed.Contains(folder);
    }

    /// <summary>The folder, or one it is in, belongs to an NSFW version: SFW mode may not name it.</summary>
    public bool IsNsfw(string folder) => Of(folder).IsNsfw;

    /// <summary>"Portraits V2" for a picture of a dataset, else the name of its folder.</summary>
    public string PlaceOf(DatasetMedia media) => Of(FolderOf(media)).Place;

    /// <param name="known">What the library knows; null: it has not answered.</param>
    public ComparerVerdict Judge(DatasetMedia media, GalleryKnowledge? known)
    {
        var folder = Of(FolderOf(media));
        if (folder.IsNsfw) return ComparerVerdict.Nsfw;
        if (folder.IsSafeVersion) return ComparerVerdict.Safe;
        if (known is null) return ComparerVerdict.NotAnswered;

        var verdict = GalleryNsfwRules.Judge(
            media, known.Checks.GetValueOrDefault(media.Path), known.Marks.TryGetValue(media.Path, out var mark) ? mark : null);
        return verdict.IsNsfw ? ComparerVerdict.Nsfw
            : verdict.Source == GalleryVerdictSource.NotChecked ? ComparerVerdict.NotChecked
            : ComparerVerdict.Safe;
    }

    private Folder Of(string folder)
    {
        if (_folders.TryGetValue(folder, out var known)) return known;

        var clean = Clean(folder);
        var isNsfw = _nsfwRoots.Contains(clean);
        for (var above = clean; above is not null && !isNsfw; above = Path.GetDirectoryName(above)) isNsfw = _nsfwFolders.Contains(above);

        var found = _versions.TryGetValue(clean, out var version)
            ? new Folder($"{version.Dataset} V{version.Version.Number}", isNsfw, !isNsfw)
            : new Folder(Path.GetFileName(clean) is { Length: > 0 } name ? name : clean, isNsfw, false);
        _folders.Add(folder, found);
        return found;
    }

    private static string FolderOf(DatasetMedia media) => Path.GetDirectoryName(media.Path) ?? "";

    private static string Clean(string folder) => folder.Length == 0 ? folder : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
}
