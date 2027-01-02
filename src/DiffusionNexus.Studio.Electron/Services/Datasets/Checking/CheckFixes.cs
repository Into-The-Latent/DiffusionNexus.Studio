using DiffusionNexus.Studio.Core.Datasets.Checking;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>Who can solve what is open (#220). The one place that says so: the boxes, the filters and the rows ask here. Studio can write captions; all else is the user's.</summary>
/// <param name="Studio">What goes away when the engine writes captions.</param>
/// <param name="You">What only the user can do, also a caption that Studio has written and that is still doubted.</param>
/// <param name="Pictures">Whose captions it would write, by file name, in the version's order.</param>
/// <param name="Tried">Pictures whose caption is exactly what Studio wrote last.</param>
public sealed record CheckFixes(IReadOnlyList<CheckFinding> Studio, IReadOnlyList<CheckFinding> You, IReadOnlyList<string> Pictures, IReadOnlySet<string> Tried)
{
    public static CheckFixes None { get; } = new([], [], [], new HashSet<string>());

    /// <summary>A new caption would solve it.</summary>
    public static bool IsAboutCaption(CheckFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Kind is CheckKind.NoCaption or CheckKind.NoCaptions or CheckKind.Refusal or CheckKind.WrongCaption or CheckKind.SameCaption or CheckKind.SameCaptionOnAll;
    }

    /// <summary>Studio has written it already, and it is doubted all the same.</summary>
    public bool IsTried(CheckFinding finding) => IsAboutCaption(finding) && You.Contains(finding);

    public bool IsByStudio(CheckFinding finding) => Studio.Contains(finding);

    /// <summary>How many of the captions Studio wrote still do not fit.</summary>
    public int StillDoubted => You.Where(IsAboutCaption).SelectMany(f => f.Pictures).Distinct(StringComparer.OrdinalIgnoreCase).Count(Tried.Contains);

    /// <param name="open">What is neither fine nor only a note.</param>
    /// <param name="written">What the engine wrote last for a picture, by its name.</param>
    public static CheckFixes Of(IReadOnlyList<CheckFinding> open, IReadOnlyList<CheckedPicture> pictures, IReadOnlyDictionary<string, string>? written)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(pictures);

        // A caption that cannot be read is not replaced either.
        var tried = pictures.Where(p => written?.GetValueOrDefault(p.Name) is { } text && p.Caption == text).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] writable = [.. pictures.Where(p => p.Caption is not null).Select(p => p.Name).Where(n => !tried.Contains(n))];

        var mine = open.ToLookup(f => IsAboutCaption(f) && WhoseOf(f).Any());
        var names = mine[true].SelectMany(WhoseOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new CheckFixes([.. mine[true]], [.. mine[false]], [.. writable.Where(names.Contains)], tried);

        // What is about the whole set names none.
        IEnumerable<string> WhoseOf(CheckFinding finding) => finding.Pictures.Count == 0 ? writable : finding.Pictures.Intersect(writable, StringComparer.OrdinalIgnoreCase);
    }
}
