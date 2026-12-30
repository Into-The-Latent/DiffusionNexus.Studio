using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>Which findings the Check step lists. All but the last two hold what is to fix or to look at.</summary>
public enum CheckFilter
{
    All,
    Caption,
    Picture,
    Twice,
    Notes,
    Ignored
}

/// <summary>What became of a row since it was listed.</summary>
public enum CheckRowState
{
    Open,
    InOrder,
    Ignored,

    /// <summary>It was ignored, and the user took that back.</summary>
    CountsAgain,
    Trash,

    /// <summary>The picture is another one than was looked at.</summary>
    Changed,

    /// <summary>The picture is no longer in the version.</summary>
    Gone
}

/// <summary>A row of the Check step (#139): one picture with all its findings, or one finding about several pictures or the set.</summary>
/// <param name="Pictures">By file name. Also those that a finding named when it was listed and does not any more.</param>
/// <param name="Findings">What still holds.</param>
/// <param name="Last">What held last: when nothing does any more, what the row was about.</param>
/// <param name="HasCaptionBox">It had a finding about its picture's caption. The box stays when that is gone, because Undo is in it.</param>
public sealed record CheckRow(
    string Key, bool IsOfOnePicture, IReadOnlyList<string> Pictures, IReadOnlyList<CheckFinding> Findings, IReadOnlyList<CheckFinding> Last, CheckRowState State, bool HasCaptionBox);

public static class CheckRows
{
    /// <summary>The rows of a filter: the heaviest first, and what is about the whole set before the pictures.</summary>
    public static IReadOnlyList<CheckRow> Of(CheckView view, CheckFilter filter)
    {
        ArgumentNullException.ThrowIfNull(view);

        // The findings are in that order already, and grouping keeps it.
        return [.. view.Findings.Where(f => IsIn(view, f, filter)).GroupBy(f => IsOfOne(f) ? f.Pictures[0] : f.Id, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            CheckFinding[] findings = [.. g];
            var isOfOne = IsOfOne(findings[0]);
            return new CheckRow(g.Key, isOfOne, findings[0].Pictures, findings, findings, CheckRowState.Open, isOfOne && findings.Any(f => f.Group == CheckGroup.Caption));
        })];
    }

    /// <summary>
    /// The rows after something changed, with every row that was there in its place: the user is at one of them, with the mouse or in its caption box. What is new comes last.
    /// </summary>
    public static IReadOnlyList<CheckRow> Merge(IReadOnlyList<CheckRow> before, CheckView view, IReadOnlyList<DatasetPictureItem> items, CheckFilter filter)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(items);

        var fresh = Of(view, filter).ToList();
        var taken = new CheckRow?[before.Count];
        for (var i = 0; i < before.Count; i++) taken[i] = Take(r => string.Equals(r.Key, before[i].Key, StringComparison.OrdinalIgnoreCase));

        // The same picture three times is the same finding when one of the three is in the Trash.
        for (var i = 0; i < before.Count; i++)
        {
            var row = before[i];
            if (!row.IsOfOnePicture) taken[i] ??= Take(r => !r.IsOfOnePicture && r.Findings[0].Kind == row.Last[0].Kind && r.Pictures.Intersect(row.Pictures, StringComparer.OrdinalIgnoreCase).Any());
        }

        return
        [
            .. before.Select((row, i) => taken[i] is { } now
                ? row with
                {
                    Pictures = [.. row.Pictures.Union(now.Pictures, StringComparer.OrdinalIgnoreCase)], Findings = now.Findings, Last = now.Findings, State = CheckRowState.Open,
                    HasCaptionBox = row.HasCaptionBox || now.HasCaptionBox
                }
                : row with { Findings = [], State = StateOf(row, view, items) }),
            .. fresh
        ];

        CheckRow? Take(Predicate<CheckRow> which)
        {
            var at = fresh.FindIndex(which);
            if (at < 0) return null;

            var row = fresh[at];
            fresh.RemoveAt(at);
            return row;
        }
    }

    private static CheckRowState StateOf(CheckRow row, CheckView view, IReadOnlyList<DatasetPictureItem> items)
    {
        var last = row.Last.Select(f => f.Fingerprint).ToHashSet();
        if (view.Findings.FirstOrDefault(f => last.Contains(f.Fingerprint)) is { } still) return view.IsFine(still) ? CheckRowState.Ignored : CheckRowState.CountsAgain;

        if (row.IsOfOnePicture)
        {
            var item = items.FirstOrDefault(i => string.Equals(i.Media.Name, row.Pictures[0], StringComparison.OrdinalIgnoreCase));
            if (item is null) return CheckRowState.Gone;
            if (item.Rating == ImageRating.Trash) return CheckRowState.Trash;
        }

        return view.Pictures.Any(p => p.Measure is null && row.Pictures.Contains(p.Name, StringComparer.OrdinalIgnoreCase)) ? CheckRowState.Changed : CheckRowState.InOrder;
    }

    private static bool IsOfOne(CheckFinding finding) => !finding.IsAboutSet && finding.Pictures.Count == 1;

    private static bool IsIn(CheckView view, CheckFinding finding, CheckFilter filter)
    {
        if (view.IsFine(finding)) return filter == CheckFilter.Ignored;

        return filter switch
        {
            CheckFilter.Ignored => false,
            CheckFilter.Notes => finding.Weight == CheckWeight.Note,
            _ when finding.Weight == CheckWeight.Note => false,
            CheckFilter.Caption => finding.Group == CheckGroup.Caption,
            CheckFilter.Picture => finding.Group == CheckGroup.Picture,
            CheckFilter.Twice => finding.Group == CheckGroup.Twice,
            _ => true
        };
    }
}
