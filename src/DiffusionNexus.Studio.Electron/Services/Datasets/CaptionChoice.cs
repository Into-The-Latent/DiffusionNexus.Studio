using System.Globalization;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>What the user wants written (#117): which pictures get a caption, and how it is to be.</summary>
/// <param name="ThenCheck">And check the set when they are written (#157).</param>
public sealed record CaptionChoice(IReadOnlyList<DatasetPictureItem> Items, CaptionWish Wish, bool ThenCheck = false)
{
    /// <summary>The engine can begin a run right now.</summary>
    public static bool CanWrite(EngineState engine, ICaptionWriter writer) =>
        engine is { Stage: EngineStage.Ready, Installed.ModelIsThere: true, IsRemoving: false, IsChangingModel: false } && !writer.IsRunning;

    /// <summary>How the caption dialog was left. The trigger word is not kept.</summary>
    public static CaptionWish WishOf(CaptionDialogSetting setting, string trigger) => new(setting.Instruction, trigger, setting.MostWords, setting.LeaveOut);

    public static async Task<CaptionDialogSetting> SettingAsync(IStudioSettingsStore settings) => (await LoadAsync(settings)).Setting;

    /// <summary>The same for whoever saves it later: what could not be read must not be written over with the defaults that stand in for it.</summary>
    public static async Task<(CaptionDialogSetting Setting, IReadOnlyList<CaptionPreset> Presets, bool IsUnread)> LoadAsync(IStudioSettingsStore settings)
    {
        try
        {
            var load = await settings.LoadAsync();
            return (load.Settings.CaptionDialog, load.Settings.CaptionPresets, load.IsUnread);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return (CaptionDialogSetting.Default, [], true);
        }
    }

    /// <summary>For the next time. Not being able to keep it is no reason to write nothing.</summary>
    public static async Task KeepAsync(IStudioSettingsStore settings, CaptionDialogSetting setting, bool wasUnread, ILogger logger)
    {
        if (wasUnread)
        {
            logger.Warning("The settings of the caption dialog were not saved: they could not be read before");
            return;
        }

        try
        {
            await settings.SaveCaptionDialogAsync(setting);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            logger.Warning("The settings of the caption dialog could not be saved", exception: ex);
        }
    }

    /// <summary>What was typed into a box for the most words; null: no limit.</summary>
    public static int? WordsOf(string? typed) => int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var most) && most > 0 ? most : null;

    /// <summary>
    /// What the engine can write of these: pictures, one for each caption file, and none with a text of the user's that is not on the disk yet.
    /// </summary>
    public static IReadOnlyList<DatasetPictureItem> Writable(IEnumerable<DatasetPictureItem> items) =>
        [.. items.Where(i => !i.Media.IsVideo && !i.HasUnsavedCaption).DistinctBy(i => DatasetFiles.BaseName(i.Media.Name), StringComparer.OrdinalIgnoreCase)];

    /// <summary>The trigger word of a version, when its captions show one.</summary>
    public static string TriggerOf(IEnumerable<DatasetPictureItem> items) =>
        CaptionText.CommonFirstWord(items.Where(i => i.HasCaption).Select(i => i.SavedCaption));
}
