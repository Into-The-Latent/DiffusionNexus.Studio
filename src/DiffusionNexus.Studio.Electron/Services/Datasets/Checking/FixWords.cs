using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Engine;
using DiffusionNexus.Studio.Engine.Captions;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>What the two boxes under the rating say (#220).</summary>
internal static class FixWords
{
    public const string Nothing = "Nothing at the moment.";
    public const string NotLooked = "Nobody knows yet: check first.";
    public const string Elsewhere = "Studio is writing other captions right now. After that it can write these.";
    public const string NoEngine = "Studio needs its engine for that, and it is not ready.";

    /// <summary>"as whole sentences": how the captions are going to be. Nobody sees the caption window here.</summary>
    public static string How(CaptionDialogSetting setting, IReadOnlyList<CaptionPreset> presets) =>
        CaptionPresets.OriginOf(setting, presets) is { } preset ? $"with your preset “{preset.Name}”"
        : CaptionAsk.Of(setting.Instruction) is { } ask ? ask.Form == CaptionForm.Tags ? "as tags" : "as whole sentences"
        : "with your own instruction";

    /// <summary>"Writes 7 captions as whole sentences, beginning with “sks”. “Undo all” brings the old ones back."</summary>
    /// <param name="trigger">The word each of them begins with; empty: none. Nobody sees it anywhere else before.</param>
    public static string Offer(int captions, string how, string trigger) =>
        $"Writes {Captions(captions, how)}{(trigger.Length > 0 ? $", beginning with “{trigger}”" : "")}. “Undo all” brings the old ones back.";

    /// <summary>The same after a run, behind what came of that one.</summary>
    public static string Next(int captions, string how) => $"“Fix all” writes {Captions(captions, how)}.";

    private static string Captions(int captions, string how) => $"{DatasetText.Captions(captions)}{(how.Length > 0 ? $" {how}" : "")}";

    /// <summary>What became of it.</summary>
    /// <param name="doubted">Pictures with a caption of Studio's that is still doubted, also of an earlier run.</param>
    public static string Done(CaptionRun run, IReadOnlySet<string> doubted)
    {
        var there = run.Entries.Where(e => e is { Step: CaptionStep.Written, IsTakenBack: false }).ToList();
        // Another picture may have the same caption file, and be the one that is named.
        var files = doubted.Select(CheckFixes.KeyOf).ToHashSet();
        var still = there.Count(e => files.Contains(CheckFixes.KeyOf(e.Target.Media.Name)));
        var (written, failed, kept) = (there.Count, CaptionWords.Count(run, CaptionStep.Failed), CaptionWords.Count(run, CaptionStep.Skipped));
        return string.Join(' ', new[]
        {
            run.Problem,
            run.End == CaptionRunEnd.Stopped ? "Stopped." : null,
            written == 0 ? "No caption was written." : $"{DatasetText.Captions(written)} written.",
            written == 0 || still == 0 ? null : still == 1 ? "1 is still doubted: see “Only you”." : $"{LibraryText.Number(still)} are still doubted: see “Only you”.",
            failed == 0 ? null : $"{LibraryText.Number(failed)} did not work: the Captions step says why.",
            kept == 0 ? null : kept == 1 ? "1 was left as it is." : $"{LibraryText.Number(kept)} were left as they are."
        }.OfType<string>());
    }
}
