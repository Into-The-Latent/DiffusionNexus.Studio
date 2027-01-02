using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>Who can solve a finding.</summary>
public enum Solver
{
    /// <summary>The engine writes a caption.</summary>
    Studio,

    /// <summary>It has done so, and the caption is doubted all the same.</summary>
    Tried,
    You
}

/// <summary>A caption the engine has written, and for which picture: another file under the name is another picture.</summary>
public sealed record WrittenCaption(string Picture, long Length, DateTime LastWriteUtc, string Text);

/// <summary>
/// Who can solve what is open (#220). The one place that says so: the boxes, the filters and the rows ask here. Studio can write captions; all else is the user's.
/// </summary>
/// <param name="Pictures">Whose captions Studio would write, by file name, in the version's order.</param>
/// <param name="Doubted">Pictures whose caption Studio has written, and that is still doubted.</param>
public sealed record CheckFixes(IReadOnlyList<string> Pictures, IReadOnlySet<string> Doubted)
{
    private HashSet<string> _writable = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _tried = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _approved = new(StringComparer.OrdinalIgnoreCase);

    public static CheckFixes None { get; } = new([], new HashSet<string>());

    /// <summary>How many captions that are: pictures that differ only in their extension have one between them.</summary>
    public int Captions { get; private init; }

    /// <summary>A new caption would solve it.</summary>
    public static bool IsAboutCaption(CheckFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Kind is CheckKind.NoCaption or CheckKind.NoCaptions or CheckKind.Refusal or CheckKind.WrongCaption or CheckKind.SameCaption or CheckKind.SameCaptionOnAll;
    }

    /// <summary>Also for one that was called fine.</summary>
    public Solver Of(CheckFinding finding)
    {
        if (!IsAboutCaption(finding)) return Solver.You;

        // What is about the whole set names no picture.
        if (finding.Pictures.Count == 0) return _writable.Count > 0 ? Solver.Studio : _tried.Count > 0 ? Solver.Tried : Solver.You;
        return finding.Pictures.Any(_writable.Contains) || (finding.Pictures.Count == 1 && _approved.Contains(finding.Pictures[0])) ? Solver.Studio
            : finding.Pictures.Any(_tried.Contains) ? Solver.Tried : Solver.You;
    }

    /// <param name="open">What is neither fine nor only a note.</param>
    /// <param name="written">What the engine wrote last, by <see cref="KeyOf"/>.</param>
    /// <param name="fine">What the user has called fine.</param>
    public static CheckFixes Of(IReadOnlyList<CheckFinding> open, IReadOnlyList<CheckedPicture> pictures, IReadOnlyDictionary<string, WrittenCaption>? written, IEnumerable<CheckFinding>? fine = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(pictures);

        // Only what the check has looked at: a picture that came later may have a good caption, and a finding about the whole set is not about it. A caption that cannot be read is not
        // replaced, and of a picture that cannot be read the engine writes none.
        var judged = pictures.Where(p => p.IsJudged && p.Caption is not null && p.Measure!.State != MeasureState.Unreadable).ToList();
        // A caption somebody has called fine stays, also when it is equal to another one. And what the user has written after the engine's try is his own.
        var approved = (fine ?? []).Where(f => IsAboutCaption(f) && f.Pictures.Count == 1).Select(f => f.Pictures[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (tried, writable) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var picture in judged)
        {
            var text = WrittenFor(picture);
            if (text is not null && text == picture.Caption) tried.Add(picture.Name);
            else if ((text is null || string.IsNullOrWhiteSpace(picture.Caption)) && !approved.Contains(picture.Name)) writable.Add(picture.Name);
        }

        var fixes = new CheckFixes([], new HashSet<string>()) { _writable = writable, _tried = tried, _approved = approved };

        var (mine, doubted) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var finding in open.Where(IsAboutCaption))
        {
            IEnumerable<string> about = finding.Pictures.Count == 0 ? judged.Select(p => p.Name) : finding.Pictures;
            foreach (var name in about)
            {
                if (writable.Contains(name)) mine.Add(name);
                else if (tried.Contains(name)) doubted.Add(name);
            }
        }

        string[] names = [.. judged.Select(p => p.Name).Where(mine.Contains)];
        return fixes with { Pictures = names, Doubted = doubted, Captions = names.DistinctBy(KeyOf).Count() };

        string? WrittenFor(CheckedPicture picture) => written?.GetValueOrDefault(KeyOf(picture.Name)) is { } it
            && (!string.Equals(it.Picture, picture.Name, StringComparison.OrdinalIgnoreCase) || (it.Length == picture.Length && it.LastWriteUtc == picture.LastWriteUtc)) ? it.Text : null;
    }

    /// <summary>The caption file of a picture.</summary>
    public static string KeyOf(string picture) => DatasetFiles.BaseName(picture).ToUpperInvariant();
}
