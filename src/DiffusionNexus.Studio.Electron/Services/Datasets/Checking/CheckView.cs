using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>What the check says about a version right now (#139): from what was measured, and from the page's pictures with their captions and ratings as they are saved.</summary>
/// <param name="Pictures">The ones a training would use, whether or not they were looked at.</param>
/// <param name="Findings">All of them, also what the user called fine.</param>
/// <param name="Kind">The user's choice, or what the category proposes.</param>
/// <param name="NotMeasured">Pictures nobody has looked at as they are now.</param>
public sealed record CheckView(
    CheckRecord Record, IReadOnlyList<CheckedPicture> Pictures, IReadOnlyList<CheckFinding> Findings, CheckSummary Summary, LoraKind Kind,
    int Videos, int Animated, int Trash, int NotMeasured, int UnreadCaptions)
{
    public bool WasChecked => Record.Last is not null;

    /// <summary>The word many captions begin with, as long as the user has not said whether it is the trigger word.</summary>
    public string? ProposedTrigger => Findings.FirstOrDefault(f => f.Kind == CheckKind.TriggerQuestion)?.Facts.Word;

    public bool IsFine(CheckFinding finding) => Record.Fine.Contains(finding.Fingerprint);

    /// <param name="proposed">What the LoRA learns, unless the user has said it.</param>
    /// <param name="before">The last view: it is given back when it would be the same.</param>
    public static CheckView Of(CheckRecord record, IReadOnlyList<DatasetPictureItem> items, LoraKind proposed, CheckView? before = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(items);

        var kind = record.Settings.Kind ?? proposed;
        var videos = items.Count(i => i.Media.IsVideo);
        var trash = items.Count(i => !i.Media.IsVideo && i.Rating == ImageRating.Trash);
        List<CheckedPicture> pictures = [.. items.Where(i => !i.Media.IsVideo && i.Rating != ImageRating.Trash).Select(i => new CheckedPicture(
            i.Media.Name, i.Media.Length, i.Media.LastWriteUtc, i.IsCaptionUnreadable ? null : i.SavedCaption, MeasureOf(record, i)))];
        if (before is not null && ReferenceEquals(before.Record, record) && (before.Kind, before.Videos, before.Trash) == (kind, videos, trash) && before.Pictures.SequenceEqual(pictures))
            return before;

        var findings = CheckRules.Judge(pictures, record.Pairs, record.Settings, kind);

        // Plain "Ready" needs the captions compared with their pictures, which this Studio cannot do yet.
        var sum = CheckSummary.Of(pictures, findings, record.Fine, everythingWasChecked: false);
        return new CheckView(record, pictures, findings, sum, kind, videos, pictures.Count(p => p.Measure?.State == MeasureState.Animated), trash,
            pictures.Count(p => p.Measure is null), pictures.Count(p => p.Caption is null));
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
