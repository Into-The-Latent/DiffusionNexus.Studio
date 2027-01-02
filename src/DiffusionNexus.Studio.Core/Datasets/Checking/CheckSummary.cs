namespace DiffusionNexus.Studio.Core.Datasets.Checking;

public enum CheckVerdict
{
    NotReady,
    LookFirst,

    /// <summary>Nothing was found, but not everything was looked at.</summary>
    ReadyAsFar,
    Ready
}

/// <summary>The list of work on a version (#139). How good the version is, <see cref="CheckRating"/> says.</summary>
/// <param name="InOrder">Judged pictures without an open Fix or Look.</param>
/// <param name="Fixes">Open findings to fix.</param>
/// <param name="PicturesToLookAt">Pictures with an open Look. A finding about the set names none.</param>
/// <param name="Notes">Open ones.</param>
public sealed record CheckSummary(CheckVerdict Verdict, int InOrder, int Judged, int Fixes, int PicturesToLookAt, int Notes)
{
    /// <param name="fine">The fingerprints of what the user called fine.</param>
    /// <param name="everythingWasChecked">Every picture and every caption, by every layer the verdict needs.</param>
    public static CheckSummary Of(IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<CheckFinding> findings, IReadOnlySet<string> fine, bool everythingWasChecked)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(fine);

        var open = findings.Where(f => !fine.Contains(f.Fingerprint)).ToList();
        var looks = open.Where(f => f.Weight == CheckWeight.Look).ToList();
        var fixes = open.Count(f => f.Weight == CheckWeight.Fix);

        var judged = pictures.Count(p => p.IsJudged);
        var inOrder = judged - NamesIn(open.Where(f => f.Weight != CheckWeight.Note));
        return new CheckSummary(
            fixes > 0 ? CheckVerdict.NotReady : looks.Count > 0 ? CheckVerdict.LookFirst : everythingWasChecked ? CheckVerdict.Ready : CheckVerdict.ReadyAsFar,
            inOrder, judged, fixes, NamesIn(looks), open.Count(f => f.Weight == CheckWeight.Note));
    }

    private static int NamesIn(IEnumerable<CheckFinding> findings) =>
        findings.Where(f => !f.IsAboutSet).SelectMany(f => f.Pictures).Distinct(StringComparer.OrdinalIgnoreCase).Count();
}
