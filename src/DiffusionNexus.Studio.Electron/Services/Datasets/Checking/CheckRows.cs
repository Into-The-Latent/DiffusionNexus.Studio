using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>Which findings the Check step lists. All but the last two hold what is to fix or to look at.</summary>
public enum CheckFilter
{
    All,

    /// <summary>What Studio can solve (#220).</summary>
    Studio,

    /// <summary>What only the user can solve.</summary>
    You,

    /// <summary>What repeats in the pictures (#199).</summary>
    Variety,

    /// <summary>What does not belong (#215).</summary>
    Belongs,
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

    /// <summary>It repeats as before, but something else repeats more, and only that is a finding.</summary>
    StillRepeats,

    /// <summary>It repeats less, too little for a finding, and nothing else holds the variety back more.</summary>
    Better,

    /// <summary>Nobody can say it any more: its caption or picture cannot be compared now.</summary>
    Unknown,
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
/// <param name="Findings">With those that do not hold any more, in their places: nothing below the row moves when one is settled.</param>
/// <param name="HasCaptionBox">It had a finding about its picture's caption. The box stays when that is gone, because Undo is in it.</param>
public sealed record CheckRow(
    string Key, bool IsOfOnePicture, IReadOnlyList<string> Pictures, IReadOnlyList<CheckRowFinding> Findings, bool HasCaptionBox)
{
    /// <summary>Open as long as one of its findings is.</summary>
    public CheckRowState State => Findings.Any(f => f.State == CheckRowState.Open) ? CheckRowState.Open : Findings[0].State;
}

/// <param name="Finding">As it held last.</param>
/// <param name="Solver">Who could solve it when it held last. What a row says of that stays when it is settled: the line would change its length.</param>
public sealed record CheckRowFinding(CheckFinding Finding, CheckRowState State, Solver Solver);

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
            return new CheckRow(g.Key, isOfOne, findings[0].Pictures, [.. findings.Select(f => new CheckRowFinding(f, CheckRowState.Open, view.Fixes.Of(f)))], isOfOne && findings.Any(f => f.Group == CheckGroup.Caption));
        })];
    }

    /// <summary>
    /// The rows after something changed, with every row that was there in its place: the user is at one of them, with the mouse or in its caption box. What is new comes last.
    /// </summary>
    /// <param name="last">
    /// What was shown before: a picture whose caption is another one since gets its new findings in its own row, because the user wrote it there. Anything else that is found
    /// of a listed picture, e.g. by the tagger minutes later, is a row of its own at the end: a row that grows would push the ones below it. Null: always in its own row.
    /// </param>
    public static IReadOnlyList<CheckRow> Merge(IReadOnlyList<CheckRow> before, CheckView view, IReadOnlyList<DatasetPictureItem> items, CheckFilter filter, CheckView? last = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(items);

        var fresh = Of(view, filter).ToList();
        var pictures = view.Pictures.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var taken = new CheckRow?[before.Count];
        TakePictures();
        for (var i = 0; i < before.Count; i++) if (!before[i].IsOfOnePicture) taken[i] = Take(r => string.Equals(r.Key, before[i].Key, StringComparison.OrdinalIgnoreCase));

        // The same picture three times is the same finding when one of the three is in the Trash. A picture can also have changed to another group: each row
        // goes on as the one it has the most pictures in common with.
        var likely =
            from i in Enumerable.Range(0, before.Count).Where(i => taken[i] is null && !before[i].IsOfOnePicture)
            from row in fresh
            where !row.IsOfOnePicture && row.Findings[0].Finding.Kind == before[i].Findings[0].Finding.Kind
            let common = row.Pictures.Intersect(before[i].Pictures, StringComparer.OrdinalIgnoreCase).Count()
            where common > 0
            orderby common descending, i
            select (i, row);
        foreach (var (i, row) in likely.ToList()) taken[i] ??= Take(r => ReferenceEquals(r, row));

        var findings = new Dictionary<string, CheckFinding>(StringComparer.OrdinalIgnoreCase);
        foreach (var finding in view.Findings) findings.TryAdd(finding.Id, finding);
        var there = items.ToDictionary(i => i.Media.Name, StringComparer.OrdinalIgnoreCase);

        return
        [
            .. before.Select((row, i) => row with
            {
                Pictures = [.. row.Pictures.Union(taken[i]?.Pictures ?? [], StringComparer.OrdinalIgnoreCase)],
                Findings = FindingsOf(row, taken[i]?.Findings ?? []),
                HasCaptionBox = row.HasCaptionBox || taken[i] is { HasCaptionBox: true }
            }),
            .. fresh
        ];

        // Each row of a picture goes on with its own findings.
        void TakePictures()
        {
            var listed = Enumerable.Range(0, before.Count).Where(i => before[i].IsOfOnePicture).ToLookup(i => before[i].Pictures[0], StringComparer.OrdinalIgnoreCase);
            var captions = last?.Pictures.ToDictionary(p => p.Name, p => p.Caption, StringComparer.OrdinalIgnoreCase);
            for (var at = fresh.Count - 1; at >= 0; at--)
            {
                var row = fresh[at];
                if (!row.IsOfOnePicture || !listed.Contains(row.Pictures[0])) continue;

                int[] rows = [.. listed[row.Pictures[0]]];
                var others = row.Findings.ToList();
                foreach (var i in rows)
                {
                    CheckRowFinding[] own = [.. others.Where(n => before[i].Findings.Any(f => IsTheSame(n, f)))];
                    others.RemoveAll(own.Contains);
                    taken[i] = Part(row, before[i].Key, own);
                }

                var isEdited = captions is null || (captions.TryGetValue(row.Pictures[0], out var then) && pictures[row.Pictures[0]].Caption != then);
                if (others.Count == 0)
                {
                    fresh.RemoveAt(at);
                }
                else if (isEdited)
                {
                    // At the box he wrote in, when there is one.
                    var i = rows.LastOrDefault(r => before[r].HasCaptionBox, rows[0]);
                    taken[i] = Part(row, before[i].Key, [.. taken[i]!.Findings, .. others]);
                    fresh.RemoveAt(at);
                }
                else
                {
                    fresh[at] = Part(row, $"{row.Pictures[0]}|{rows.Length}", others);
                }
            }

            static CheckRow Part(CheckRow row, string key, IReadOnlyList<CheckRowFinding> findings) =>
                row with { Key = key, Findings = findings, HasCaptionBox = findings.Any(f => f.Finding.Group == CheckGroup.Caption) };
        }

        CheckRow? Take(Predicate<CheckRow> which)
        {
            var at = fresh.FindIndex(which);
            if (at < 0) return null;

            var row = fresh[at];
            fresh.RemoveAt(at);
            return row;
        }

        IReadOnlyList<CheckRowFinding> FindingsOf(CheckRow row, IReadOnlyList<CheckRowFinding> now)
        {
            // The one about several pictures is the same also when it names fewer of them.
            if (!row.IsOfOnePicture && now.Count > 0) return now;

            return
            [
                .. row.Findings.Select(f => now.FirstOrDefault(n => IsTheSame(n, f)) ?? NotListed(f.Finding, f.Solver, row)),
                .. now.Where(n => !row.Findings.Any(f => IsTheSame(n, f)))
            ];
        }

        // One that this filter does not list any more.
        CheckRowFinding NotListed(CheckFinding finding, Solver solver, CheckRow row)
        {
            // It may hold all the same, also for another text than the one it was called fine for.
            if (findings.TryGetValue(finding.Id, out var now))
                return new CheckRowFinding(now, view.IsFine(now) ? CheckRowState.Ignored : filter == CheckFilter.Ignored ? CheckRowState.CountsAgain : CheckRowState.Open, view.IsFine(now) ? solver : view.Fixes.Of(now));

            if (row.IsOfOnePicture)
            {
                if (!there.TryGetValue(row.Pictures[0], out var item)) return new CheckRowFinding(finding, CheckRowState.Gone, solver);
                if (item.Rating == ImageRating.Trash) return new CheckRowFinding(finding, CheckRowState.Trash, solver);
            }

            if (row.Pictures.Any(p => pictures.TryGetValue(p, out var it) && it.Measure is null)) return new CheckRowFinding(finding, CheckRowState.Changed, solver);
            if (finding.Kind == CheckKind.Repeats && view.Variety.Axes.FirstOrDefault(a => a.Aspect == finding.Facts.Aspect) is { Level: <= DatasetLevel.Fair, IsAsked: false } axis)
                return new CheckRowFinding(finding, axis.Level > view.Variety.Level ? CheckRowState.StillRepeats : CheckRowState.Better, solver);
            return new CheckRowFinding(finding, view.CanTell(finding, row.IsOfOnePicture ? pictures.GetValueOrDefault(row.Pictures[0]) : null) ? CheckRowState.InOrder : CheckRowState.Unknown, solver);
        }

        static bool IsTheSame(CheckRowFinding a, CheckRowFinding b) => string.Equals(a.Finding.Id, b.Finding.Id, StringComparison.OrdinalIgnoreCase);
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
            CheckFilter.Studio => view.Fixes.Of(finding) == Solver.Studio,
            CheckFilter.You => view.Fixes.Of(finding) != Solver.Studio,
            CheckFilter.Variety => finding.Group == CheckGroup.Variety,
            CheckFilter.Belongs => finding.Group == CheckGroup.Belongs,
            CheckFilter.Caption => finding.Group == CheckGroup.Caption,
            CheckFilter.Picture => finding.Group == CheckGroup.Picture,
            CheckFilter.Twice => finding.Group == CheckGroup.Twice,
            _ => true
        };
    }
}
