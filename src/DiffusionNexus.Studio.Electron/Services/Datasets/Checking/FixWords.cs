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

    /// <summary>"Writes 7 captions as whole sentences. “Undo all” brings the old ones back."</summary>
    public static string Offer(int pictures, string how) =>
        $"Writes {DatasetText.Captions(pictures)}{(how.Length > 0 ? $" {how}" : "")}. “Undo all” brings the old ones back.";

    /// <summary>What became of it.</summary>
    /// <param name="doubted">How many of the captions still do not fit their pictures.</param>
    public static string Done(CaptionRun run, int doubted)
    {
        var (written, failed, kept) = (CaptionWords.Count(run, CaptionStep.Written), CaptionWords.Count(run, CaptionStep.Failed), CaptionWords.Count(run, CaptionStep.Skipped));
        return string.Join(' ', new[]
        {
            run.Problem,
            run.End == CaptionRunEnd.Stopped ? "Stopped." : null,
            written == 0 ? "No caption was written." : $"{DatasetText.Captions(written)} written.",
            written == 0 || doubted == 0 ? null : doubted == 1 ? "1 is still doubted: see “Only you”." : $"{LibraryText.Number(doubted)} are still doubted: see “Only you”.",
            failed == 0 ? null : $"{LibraryText.Number(failed)} did not work.",
            kept == 0 ? null : kept == 1 ? "1 was left as it is." : $"{LibraryText.Number(kept)} were left as they are."
        }.OfType<string>());
    }
}
