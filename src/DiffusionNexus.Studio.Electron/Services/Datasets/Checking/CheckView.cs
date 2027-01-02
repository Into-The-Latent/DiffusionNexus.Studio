using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>What the check says about a version right now (#139): from what was measured, and from the page's pictures with their captions and ratings as they are saved.</summary>
/// <param name="Pictures">The ones a training would use, whether or not they were looked at.</param>
/// <param name="Findings">All of them, also what the user called fine.</param>
/// <param name="Kind">The user's choice, or what the category proposes.</param>
/// <param name="NotMeasured">Pictures nobody has looked at as they are now.</param>
/// <param name="Captions">Written captions of pictures that were looked at.</param>
/// <param name="NotCompared">Those of them whose pictures the tagger has not seen (#141).</param>
/// <param name="CannotSay">Those whose pictures it has seen, but which could not be compared: too few words it knows, or too few pictures.</param>
/// <param name="Variety">What repeats in the pictures (#199).</param>
/// <param name="Rating">How good the version is (#200).</param>
/// <param name="Belongs">What has to be the same in all pictures, and whether it is (#215).</param>
public sealed record CheckView(
    CheckRecord Record, IReadOnlyList<CheckedPicture> Pictures, IReadOnlyList<CheckFinding> Findings, CheckSummary Summary, LoraKind Kind,
    int Videos, int Animated, int Trash, int NotMeasured, int UnreadCaptions, int Captions, int NotCompared, int CannotSay, VarietyReport Variety, CheckRating Rating, BelongsReport Belongs)
{
    private WordScores? _scores;
    private IReadOnlyDictionary<string, WrittenCaption>? _written;

    // How each caption fits that could be held against the pictures at all.
    private Dictionary<string, CaptionFit> _fits = [];

    public bool WasChecked => Record.Last is not null;

    /// <summary>The word many captions begin with, as long as the user has not said whether it is the trigger word.</summary>
    public string? ProposedTrigger => Findings.FirstOrDefault(f => f.Kind == CheckKind.TriggerQuestion)?.Facts.Word;

    /// <summary>Pictures that do not move, also those nobody has looked at yet.</summary>
    public int Stills => Pictures.Count(p => p.Measure?.State != MeasureState.Animated);

    /// <summary>Pictures that can be read and that the tagger has not seen.</summary>
    public int NotSeen => Pictures.Count(p => p.Measure?.State == MeasureState.Measured && _scores?.Has(p.Name) != true);

    /// <summary>Pictures the tagger can look at, as far as anybody knows.</summary>
    public int MayBeSeen => Pictures.Count(p => p.Measure?.State is null or MeasureState.Measured);

    /// <summary>What is not fine and not only a note. Kept, because every sentence of the rating asks for it, and each fingerprint is worked out anew.</summary>
    public IReadOnlyList<CheckFinding> Open { get; private init; } = [];

    /// <summary>Who can solve what is open (#220).</summary>
    public CheckFixes Fixes { get; private init; } = CheckFixes.None;

    /// <summary>All written captions of still pictures, also of those nobody has looked at yet.</summary>
    public int Captioned => Pictures.Count(p => p.Measure?.State != MeasureState.Animated && !string.IsNullOrWhiteSpace(p.Caption));

    public bool IsFine(CheckFinding finding) => Record.Fine.Count > 0 && Record.Fine.Contains(finding.Fingerprint);

    /// <summary>There are enough pictures to hold a caption against: of all of them, or of those the tagger has seen when only these are left.</summary>
    public bool HasEnoughToCompare => Seen >= CaptionMatch.LeastPictures || (NotSeen > 0 && Pictures.Count(p => p.Measure?.State == MeasureState.Measured) >= CaptionMatch.LeastPictures);

    private int Seen => _scores is null ? 0 : Pictures.Count(p => p.IsJudged && _scores.Has(p.Name));

    /// <summary>Whether a finding of this kind would be there if it held. When not, that it is gone says nothing.</summary>
    /// <param name="picture">The one it was about; null: the set.</param>
    public bool CanTell(CheckFinding finding, CheckedPicture? picture)
    {
        ArgumentNullException.ThrowIfNull(finding);

        if (picture is not null && finding.Group == CheckGroup.Caption && picture.Caption is null) return false;

        return finding.Kind switch
        {
            CheckKind.WrongCaption => _fits.ContainsKey(finding.Pictures[0]),

            // Of a caption that is another picture's the colour is not said any more.
            CheckKind.WrongColour => _scores?.Has(finding.Pictures[0]) == true && _fits.GetValueOrDefault(finding.Pictures[0], CaptionFit.Fits) == CaptionFit.Fits,
            CheckKind.Writing => _scores?.Has(finding.Pictures[0]) == true,
            CheckKind.Shared => Seen >= CaptionMatch.LeastPictures,
            CheckKind.Differs => Belongs.Traits.FirstOrDefault(t => t.Trait == finding.Facts.Trait && t.Word == finding.Facts.Word) is { State: BelongsState.Same or BelongsState.Differs } trait
                && !trait.Unknown.Contains(finding.Pictures[0], StringComparer.OrdinalIgnoreCase),
            CheckKind.DiffersMuch => Belongs.Traits.Any(t => t.Trait == finding.Facts.Trait && t.Word == finding.Facts.Word && t.State is BelongsState.Same or BelongsState.Differs),
            CheckKind.Repeats => Variety.Axes.Any(a => a.Aspect == finding.Facts.Aspect && a.Level is not null),
            _ => true
        };
    }

    /// <param name="proposed">What the LoRA learns, unless the user has said it.</param>
    /// <param name="scores">What the tagger saw in the pictures; null: nobody has looked for it.</param>
    /// <param name="before">The last view: it is given back when it would be the same.</param>
    /// <param name="written">What Studio's engine wrote last, by <see cref="CheckFixes.KeyOf"/>: a caption that still says so is not written again.</param>
    public static CheckView Of(CheckRecord record, IReadOnlyList<DatasetPictureItem> items, LoraKind proposed, WordScores? scores = null, CheckView? before = null, IReadOnlyDictionary<string, WrittenCaption>? written = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(items);

        var kind = record.Settings.Kind ?? proposed;
        var videos = items.Count(i => i.Media.IsVideo);
        var trash = items.Count(i => !i.Media.IsVideo && i.Rating == ImageRating.Trash);
        List<CheckedPicture> pictures = [.. items.Where(i => !i.Media.IsVideo && i.Rating != ImageRating.Trash).Select(i => new CheckedPicture(
            i.Media.Name, i.Media.Length, i.Media.LastWriteUtc, i.IsCaptionUnreadable ? null : i.SavedCaption, MeasureOf(record, i)))];
        if (before is not null && ReferenceEquals(before._scores, scores) && ReferenceEquals(before._written, written) && (before.Kind, before.Videos, before.Trash) == (kind, videos, trash) && before.Pictures.SequenceEqual(pictures) && before.Record.SaysTheSameAs(record))
            return before;

        var (findings, compared, variety, belongs) = CheckRules.JudgeAll(pictures, record.Pairs, record.Settings, kind, scores);

        var animated = pictures.Count(p => p.Measure?.State == MeasureState.Animated);
        var (notMeasured, unread) = (pictures.Count(p => p.Measure is null), pictures.Count(p => p.Caption is null));
        var captions = pictures.Where(p => p.Measure?.State == MeasureState.Measured && !string.IsNullOrWhiteSpace(p.Caption)).ToList();
        var notCompared = captions.Count(p => scores?.Has(p.Name) != true);
        var cannotSay = captions.Count - notCompared - compared.Count(j => j.Fit != CaptionFit.CannotSay);

        // Plain "Ready" is said only when nothing was left out.
        var isAll = record.IsComplete && videos + animated + notMeasured + unread + notCompared + cannotSay == 0;
        var rating = CheckRating.Of(pictures, findings, record.Pairs, record.Fine, variety, notCompared + cannotSay + unread == 0, record.IsComplete, videos, belongs);
        CheckFinding[] open = [.. findings.Where(f => f.Weight != CheckWeight.Note && !(record.Fine.Count > 0 && record.Fine.Contains(f.Fingerprint)))];
        return new CheckView(
            record, pictures, findings, CheckSummary.Of(pictures, findings, record.Fine, isAll), kind, videos, animated, trash, notMeasured, unread, captions.Count, notCompared, cannotSay, variety, rating, belongs)
        {
            Open = open, Fixes = CheckFixes.Of(open, pictures, written, record.Fine.Count == 0 ? null : findings.Where(f => record.Fine.Contains(f.Fingerprint))),
            _scores = scores, _written = written, _fits = compared.Where(j => j.Fit != CaptionFit.CannotSay).ToDictionary(j => j.Picture, j => j.Fit, StringComparer.OrdinalIgnoreCase)
        };
    }

    // Another file under the name, or the same one changed, is not what was looked at.
    private static PictureMeasure? MeasureOf(CheckRecord record, DatasetPictureItem item) =>
        record.Pictures.TryGetValue(item.Media.Name, out var measure) && measure.Length == item.Media.Length && measure.LastWriteUtc == item.Media.LastWriteUtc ? measure : null;

    /// <summary>What a dataset of this category most likely teaches.</summary>
    public static LoraKind Proposed(string? category) => category switch
    {
        not null when category.Contains("style", StringComparison.OrdinalIgnoreCase) => LoraKind.Style,
        not null when category.Contains("concept", StringComparison.OrdinalIgnoreCase) => LoraKind.Concept,
        _ => LoraKind.Character
    };
}
