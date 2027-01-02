using DiffusionNexus.Studio.Core.Datasets;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// The settings file. Read and written as a JSON object rather than a fixed type, so keys a later
/// build adds survive being saved by an older one (a user who goes back to Stable keeps them).
/// Written to a temp file and moved into place, so a crash mid-write leaves the old file whole.
/// Register one instance per file: the lock lives in it, and it serialises the reads with the writes.
/// </summary>
/// <param name="logger">Null: nothing is written.</param>
public sealed class JsonStudioSettingsStore(string path, ILogger<JsonStudioSettingsStore>? logger = null) : IStudioSettingsStore
{
    // The settings are read again and again: a file that cannot be used is said once, until it can be again.
    private readonly FirstOfARow _unread = new();

    private const string ChannelKey = "channel";
    private const string SidebarCollapsedKey = "sidebarCollapsed";
    private const string ContentModeKey = "contentMode";
    private const string StartModeKey = "startMode";
    private const string LegacyDatabasePathKey = "legacyDatabasePath";
    private const string LoraFoldersKey = "loraFolders";
    private const string GalleryFoldersKey = "galleryFolders";
    private const string BaseModelFoldersKey = "baseModelFolders";
    private const string DatasetStoragePathKey = "datasetStoragePath";
    private const string DatasetCategoriesKey = "datasetCategories";
    private const string CivitaiApiKeyProtectedKey = "civitaiApiKeyProtected";
    private const string HuggingfaceApiKeyProtectedKey = "huggingfaceApiKeyProtected";
    private const string LoraViewerBaseModelsKey = "loraViewerBaseModels";
    private const string LoraViewerSortKey = "loraViewerSort";
    private const string DatasetsFlattenedKey = "datasetsFlattened";
    private const string AiToolkitFolderKey = "aiToolkitFolder";
    private const string LoraDownloadFolderKey = "loraDownloadFolder";
    private const string LoraSortByBaseModelKey = "loraSortByBaseModel";
    private const string LoraSortByCategoryKey = "loraSortByCategory";
    private const string DownloadsAtOnceKey = "downloadsAtOnce";
    private const string BrowseCivitaiFilterKey = "browseCivitaiFilter";
    private const string GalleryLayoutKey = "galleryLayout";
    private const string ComparerViewKey = "comparerView";
    private const string ComparerBarKey = "comparerBar";
    private const string EngineFolderKey = "engineFolder";
    private const string CaptionDialogKey = "captionDialog";
    private const string CaptionInstructionKey = "instruction";
    private const string CaptionMostWordsKey = "mostWords";
    private const string CaptionLeaveOutKey = "leaveOut";
    private const string CaptionOwnKey = "own";
    private const string CaptionOwnMostWordsKey = "ownMostWords";
    private const string CaptionOwnLeaveOutKey = "ownLeaveOut";
    private const string CaptionOwnPresetKey = "ownPreset";
    private const string CaptionOtherKey = "other";
    private const string CaptionOtherFromKey = "from";
    private const string CaptionPresetKey = "preset";
    private const string CaptionPlainMostWordsKey = "plainMostWords";
    private const string CaptionPlainIsTypedKey = "plainIsTyped";
    private const string CaptionPlainLeaveOutKey = "plainLeaveOut";
    private const string CaptionPresetsKey = "captionPresets";
    private const string GalleryViewKey = "galleryView";
    private const string InstallationsKey = "installations";
    private const string OldInstallationsSettledKey = "oldInstallationsSettled";

    // Inside galleryView.
    private const string GallerySortKey = "sort";
    private const string GalleryDateKey = "date";
    private const string GalleryGroupKey = "group";
    private const string GalleryKindsKey = "kinds";
    private const string GallerySubFoldersKey = "includeSubFolders";
    private const string GalleryFavoritesOnlyKey = "favoritesOnly";
    private const string GalleryTileSizeKey = "tileSize";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // The imported lists: camelCase like the other keys. Strict when reading, so an entry without a
    // path or with a text for "enabled" makes the whole list unusable (null) instead of a half-read one.
    private static readonly JsonSerializerOptions ListOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    // One writer at a time: a save is a read-change-write, and the store is a singleton shared by
    // every service that keeps a field in this file.
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Waits before try <c>n</c> (1-based) of a move or read another process blocked. Tests pass their own.</summary>
    internal Func<int, CancellationToken, Task> RetryWait { get; init; } = (_, ct) => Task.Delay(RetryDelay, ct);

    // How often a move into place or a read is tried while another process (antivirus, a second Studio) holds
    // the file, and how long it waits between: about a quarter of a second in all, then the original error.
    private const int Attempts = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(60);

    public async Task<SettingsLoad> LoadAsync(CancellationToken ct = default)
    {
        // Under the saves' gate: a read that meets a save's move into place fails the save (Windows will not replace
        // a file that is open) or reads as a reset.
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await LoadUnderGateAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SettingsLoad> LoadUnderGateAsync(CancellationToken ct)
    {
        if (!File.Exists(path)) return new SettingsLoad(Defaults, WasReset: false);

        JsonNode? document;
        try
        {
            document = JsonNode.Parse(await ReadTextAsync(ct).ConfigureAwait(false));
            // JsonObject builds its key table on first use, and only then throws for a duplicate key.
            if (document is JsonObject o) _ = o.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable, locked, half-written or not the shape we wrote: start on Stable and say so.
            // Any exception, not a list: JsonNode throws ArgumentException for a duplicate key, and the
            // page must open whatever is in this file.
            SayUnread(ex);
            return new SettingsLoad(Defaults, WasReset: true, IsUnread: true);
        }

        // Not an object at all is not the shape we wrote: start on Stable and say so.
        if (document is not JsonObject settingsObject)
        {
            SayUnread(null);
            return new SettingsLoad(Defaults, WasReset: true, IsUnread: true);
        }

        _unread.Worked();

        // The fields are read independently: a broken channel does not cost the sidebar state, and
        // a missing or odd sidebar value is just "open", never a reset (slice 1 files have none).
        // A missing channel is Stable without a reset too: each save writes only its own field, so a
        // fresh install whose first save is the sidebar has no channel yet. Only a channel value
        // that is there and unusable counts as a reset.
        var hasChannel = settingsObject.ContainsKey(ChannelKey);
        var channel = ReadChannel(settingsObject);
        // The modes, like the sidebar, never count as a reset: unusable means the safe default.
        var settings = new StudioSettings(
            channel ?? UpdateChannel.Stable,
            ReadFlag(settingsObject, SidebarCollapsedKey),
            ReadEnum(settingsObject, ContentModeKey, missing: ContentMode.Sfw, unusable: ContentMode.Sfw),
            // Missing (older files): as it was left. There but unusable (a newer build's value, a
            // damaged file): SFW, so an unreadable start setting never starts in NSFW by surprise.
            ReadEnum(settingsObject, StartModeKey, missing: StartMode.AsLeft, unusable: StartMode.Sfw),
            // The legacy path and the imported keys never count as a reset either: unusable means null.
            ReadText(settingsObject, LegacyDatabasePathKey),
            ReadImported(settingsObject),
            ReadNames(settingsObject, LoraViewerBaseModelsKey),
            ReadEnum(settingsObject, LoraViewerSortKey, missing: LoraSort.NameAsc, unusable: LoraSort.NameAsc),
            ReadFlag(settingsObject, DatasetsFlattenedKey),
            ReadText(settingsObject, AiToolkitFolderKey),
            ReadText(settingsObject, LoraDownloadFolderKey),
            // On unless the file says off: a value this build cannot read keeps the old app's default.
            ReadFlag(settingsObject, LoraSortByBaseModelKey, unusable: true),
            ReadFlag(settingsObject, LoraSortByCategoryKey, unusable: true),
            ReadDownloadsAtOnce(settingsObject),
            ReadBrowseFilter(settingsObject),
            ReadEnum(settingsObject, GalleryLayoutKey, missing: GalleryLayout.Showcase, unusable: GalleryLayout.Showcase),
            ReadGalleryView(settingsObject),
            ReadEnum(settingsObject, ComparerViewKey, missing: CompareLayout.Slider, unusable: CompareLayout.Slider),
            ReadEnum(settingsObject, ComparerBarKey, missing: CompareBar.Shown, unusable: CompareBar.Shown),
            ReadText(settingsObject, EngineFolderKey),
            ReadCaptionDialog(settingsObject),
            ReadList<InstallationSetting>(settingsObject, InstallationsKey),
            ReadFlag(settingsObject, OldInstallationsSettledKey),
            ReadCaptionPresets(settingsObject).Presets is { Count: > 0 } presets ? presets : null);
        return new SettingsLoad(settings, WasReset: hasChannel && channel is null);
    }

    private void SayUnread(Exception? reason)
    {
        if (_unread.Failed()) logger?.Warning("Studio's settings could not be read: every setting is at its default.", path, reason);
    }

    // The channel is the user's explicit choice and settles a reset, so it may replace an unusable
    // file. The sidebar state may not: overwriting a broken file with only the sidebar key would erase
    // the evidence, and the next start would run on Stable without the "settings were reset" notice.
    public Task SaveChannelAsync(UpdateChannel channel, CancellationToken ct = default) =>
        SaveKeyAsync(ChannelKey, channel.ToString(), replaceUnusableFile: true, ct);

    public Task SaveSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default) =>
        SaveKeyAsync(SidebarCollapsedKey, collapsed, replaceUnusableFile: false, ct);

    public Task SaveContentModeAsync(ContentMode mode, CancellationToken ct = default) =>
        SaveKeyAsync(ContentModeKey, mode.ToString(), replaceUnusableFile: false, ct);

    public Task SaveStartModeAsync(StartMode start, CancellationToken ct = default) =>
        SaveKeyAsync(StartModeKey, start.ToString(), replaceUnusableFile: false, ct);

    public Task SaveLegacyDatabasePathAsync(string? path, CancellationToken ct = default) =>
        path is null
            ? UpdateAsync(document => document.Remove(LegacyDatabasePathKey), replaceUnusableFile: false, ct)
            : SaveKeyAsync(LegacyDatabasePathKey, path, replaceUnusableFile: false, ct);

    // An empty filter is no saved filter: the key goes, as the legacy path's does for null. A null or empty name is
    // refused before anything is written: ReadNames would drop the whole list on the next load.
    public Task SaveLoraViewerBaseModelsAsync(IReadOnlyList<string> baseModels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(baseModels);
        if (baseModels.Any(string.IsNullOrEmpty))
            throw new ArgumentException("A base model name is null or empty.", nameof(baseModels));

        return baseModels.Count == 0
            ? UpdateAsync(document => document.Remove(LoraViewerBaseModelsKey), replaceUnusableFile: false, ct)
            : SaveKeyAsync(LoraViewerBaseModelsKey, new JsonArray([.. baseModels.Select(name => (JsonNode?)JsonValue.Create(name))]),
                replaceUnusableFile: false, ct);
    }

    public Task SaveDatasetsFlattenedAsync(bool flattened, CancellationToken ct = default) =>
        SaveKeyAsync(DatasetsFlattenedKey, flattened, replaceUnusableFile: false, ct);

    public Task SaveAiToolkitFolderAsync(string path, CancellationToken ct = default) =>
        SaveKeyAsync(AiToolkitFolderKey, path, replaceUnusableFile: false, ct);

    public Task SaveDatasetFolderAsync(string path, CancellationToken ct = default) =>
        SaveKeyAsync(DatasetStoragePathKey, path, replaceUnusableFile: false, ct);

    public Task SaveLoraViewerSortAsync(LoraSort sort, CancellationToken ct = default) =>
        SaveKeyAsync(LoraViewerSortKey, sort.ToString(), replaceUnusableFile: false, ct);

    public Task SaveGalleryLayoutAsync(GalleryLayout layout, CancellationToken ct = default) =>
        SaveKeyAsync(GalleryLayoutKey, layout.ToString(), replaceUnusableFile: false, ct);

    public Task SaveComparerViewAsync(CompareLayout layout, CancellationToken ct = default) =>
        SaveKeyAsync(ComparerViewKey, layout.ToString(), replaceUnusableFile: false, ct);

    public Task SaveComparerBarAsync(CompareBar bar, CancellationToken ct = default) =>
        SaveKeyAsync(ComparerBarKey, bar.ToString(), replaceUnusableFile: false, ct);

    public Task SaveEngineFolderAsync(string? path, CancellationToken ct = default) =>
        path is null
            ? UpdateAsync(document => document.Remove(EngineFolderKey), replaceUnusableFile: false, ct)
            : SaveKeyAsync(EngineFolderKey, path, replaceUnusableFile: false, ct);

    public Task SaveCaptionDialogAsync(CaptionDialogSetting setting, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return SaveKeyAsync(CaptionDialogKey, WriteCaptionDialog(setting), replaceUnusableFile: false, ct);
    }

    private static JsonObject WriteCaptionDialog(CaptionDialogSetting setting) =>
        new()
        {
            [CaptionInstructionKey] = setting.Instruction,
            [CaptionMostWordsKey] = setting.MostWords,
            [CaptionLeaveOutKey] = setting.LeaveOut,
            [CaptionOwnKey] = setting.Own,
            [CaptionOwnMostWordsKey] = setting.OwnMostWords,
            [CaptionOwnLeaveOutKey] = setting.OwnLeaveOut,
            [CaptionOwnPresetKey] = setting.OwnPreset,
            [CaptionOtherKey] = setting.Other is not { } other ? null : new JsonObject
            {
                [CaptionInstructionKey] = other.Instruction, [CaptionMostWordsKey] = other.MostWords, [CaptionLeaveOutKey] = other.LeaveOut, [CaptionOtherFromKey] = other.From,
            },
            [CaptionPresetKey] = setting.Preset,
            [CaptionPlainMostWordsKey] = setting.PlainMostWords,
            [CaptionPlainIsTypedKey] = setting.PlainIsTyped,
            [CaptionPlainLeaveOutKey] = setting.PlainLeaveOut,
        };

    public Task SaveGalleryViewAsync(GalleryViewSetting view, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        return SaveKeyAsync(GalleryViewKey, new JsonObject
        {
            [GallerySortKey] = view.Sort.ToString(),
            [GalleryDateKey] = view.Date.ToString(),
            [GalleryGroupKey] = view.Group.ToString(),
            [GalleryKindsKey] = view.Kinds.ToString(),
            [GallerySubFoldersKey] = view.IncludeSubFolders,
            [GalleryFavoritesOnlyKey] = view.FavoritesOnly,
            [GalleryTileSizeKey] = view.TileSize,
        }, replaceUnusableFile: false, ct);
    }

    // Refused before anything is written when a load could not read it back: ReadBrowseFilter drops the whole filter for an
    // empty word or name.
    public Task SaveBrowseCivitaiFilterAsync(BrowseFilterSetting filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!IsReadable(filter))
            throw new ArgumentException("A word or a base model name of the filter is null or empty.", nameof(filter));

        return SaveKeyAsync(BrowseCivitaiFilterKey, JsonSerializer.SerializeToNode(filter, ListOptions)!, replaceUnusableFile: false, ct);
    }

    public Task<IReadOnlyList<FolderSetting>> EditLoraFoldersAsync(
        Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default) =>
        EditListAsync(LoraFoldersKey, edit, folder => folder.Path, ct);

    public Task<IReadOnlyList<BaseModelFolderSetting>> EditBaseModelFoldersAsync(
        Func<IReadOnlyList<BaseModelFolderSetting>, IReadOnlyList<BaseModelFolderSetting>?> edit, CancellationToken ct = default) =>
        EditListAsync(BaseModelFoldersKey, edit, folder => folder.Path, ct);

    public Task<IReadOnlyList<FolderSetting>> EditGalleryFoldersAsync(
        Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default) =>
        EditListAsync(GalleryFoldersKey, edit, folder => folder.Path, ct);

    public Task<IReadOnlyList<InstallationSetting>> EditInstallationsAsync(
        Func<IReadOnlyList<InstallationSetting>, IReadOnlyList<InstallationSetting>?> edit, CancellationToken ct = default) =>
        EditListAsync(InstallationsKey, edit, installation => installation.Folder, ct);

    public async Task<IReadOnlyList<CaptionPreset>> EditCaptionPresetsAsync(
        Func<IReadOnlyList<CaptionPreset>, IReadOnlyList<CaptionPreset>?> edit, Func<CaptionDialogSetting, IReadOnlyList<CaptionPreset>, CaptionDialogSetting>? follow = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edit);
        IReadOnlyList<CaptionPreset> after = [];
        await UpdateAsync(document =>
        {
            var (current, unread) = ReadCaptionPresets(document);
            if (edit(current) is not { } next)
            {
                after = current;
                return false;
            }

            after = [.. next];
            document[CaptionPresetsKey] = new JsonArray([.. after.Select(p => JsonSerializer.SerializeToNode(p, ListOptions)), .. unread]);
            if (follow is not null && document[CaptionDialogKey] is JsonObject)
            {
                var dialog = ReadCaptionDialog(document);
                if (follow(dialog, current) is { } followed && followed != dialog) document[CaptionDialogKey] = WriteCaptionDialog(followed);
            }

            return true;
        }, replaceUnusableFile: false, ct).ConfigureAwait(false);
        return after;
    }

    public Task SaveOldInstallationsSettledAsync(CancellationToken ct = default) =>
        SaveKeyAsync(OldInstallationsSettledKey, true, replaceUnusableFile: false, ct);

    // A folder list changed as the file holds it now, in the one read-change-write (review round 1 of #42: a page that kept
    // the list from when it opened wrote over the folders an import added meanwhile). An empty list stays in the file as
    // [], so "Import again" does not fill it. Only a null path is refused: ReadList would drop the whole list for it. An
    // empty path an older file holds is read back as it is, and must not block every other change of its list.
    private async Task<IReadOnlyList<T>> EditListAsync<T>(
        string key, Func<IReadOnlyList<T>, IReadOnlyList<T>?> edit, Func<T, string?> pathOf, CancellationToken ct) where T : class
    {
        ArgumentNullException.ThrowIfNull(edit);
        IReadOnlyList<T> after = [];
        await UpdateAsync(document =>
        {
            var current = ReadList<T>(document, key) ?? [];
            if (edit(current) is not { } next)
            {
                after = current;
                return false;
            }

            if (next.Any(entry => entry is null || pathOf(entry) is null))
                throw new ArgumentException("A folder entry or its path is null.", nameof(edit));

            after = [.. next];
            document[key] = ToNode(after);
            return true;
        }, replaceUnusableFile: false, ct).ConfigureAwait(false);
        return after;
    }

    public Task SaveLoraDownloadFolderAsync(string? path, CancellationToken ct = default) =>
        SaveOrRemoveAsync(LoraDownloadFolderKey, path, ct);

    // Both ticks in one write: the example line on the page is built from the two together.
    public Task SaveLoraSortAsync(bool byBaseModel, bool byCategory, CancellationToken ct = default) =>
        UpdateAsync(document =>
        {
            document[LoraSortByBaseModelKey] = byBaseModel;
            document[LoraSortByCategoryKey] = byCategory;
            return true;
        }, replaceUnusableFile: false, ct);

    public Task SaveDownloadsAtOnceAsync(int count, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, StudioSettings.MinDownloadsAtOnce);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, StudioSettings.MaxDownloadsAtOnce);
        return SaveKeyAsync(DownloadsAtOnceKey, count, replaceUnusableFile: false, ct);
    }

    public Task SaveCivitaiApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) =>
        SaveOrRemoveAsync(CivitaiApiKeyProtectedKey, protectedText, ct);

    public Task SaveHuggingfaceApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) =>
        SaveOrRemoveAsync(HuggingfaceApiKeyProtectedKey, protectedText, ct);

    // A text key, or no key for null, as the legacy path is saved.
    private Task SaveOrRemoveAsync(string key, string? text, CancellationToken ct) =>
        text is null
            ? UpdateAsync(document => document.Remove(key), replaceUnusableFile: false, ct)
            : SaveKeyAsync(key, text, replaceUnusableFile: false, ct);

    public async Task<IReadOnlyList<string>> SaveImportedIfAbsentAsync(ImportedSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // In the order of the design's table, which is also the order of the keys returned.
        (string Key, JsonNode? Value)[] candidates =
        [
            (LoraFoldersKey, ToNode(settings.LoraFolders)),
            (GalleryFoldersKey, ToNode(settings.GalleryFolders)),
            (BaseModelFoldersKey, ToNode(settings.BaseModelFolders)),
            (DatasetStoragePathKey, ToNode(settings.DatasetStoragePath)),
            (DatasetCategoriesKey, ToNode(settings.DatasetCategories)),
            (CivitaiApiKeyProtectedKey, ToNode(settings.CivitaiApiKeyProtected)),
            (HuggingfaceApiKeyProtectedKey, ToNode(settings.HuggingfaceApiKeyProtected)),
        ];

        var written = new List<string>();
        // One read-change-write for all keys: checking and adding each key under the same lock is what
        // makes "only where absent" hold against a save that runs at the same time.
        await UpdateAsync(document =>
        {
            foreach (var (key, value) in candidates)
            {
                // Present counts, whatever it holds: null or an empty list may be the user's choice.
                if (value is null || document.ContainsKey(key)) continue;

                document[key] = value;
                written.Add(key);
            }

            return written.Count > 0;
        }, replaceUnusableFile: false, ct).ConfigureAwait(false);
        return written;
    }

    // Writes one key and keeps every other key as it is in the file, whatever its value: a channel
    // this build cannot read survives a sidebar save.
    private Task SaveKeyAsync(string key, JsonNode value, bool replaceUnusableFile, CancellationToken ct) =>
        UpdateAsync(document =>
        {
            document[key] = value;
            return true;
        }, replaceUnusableFile, ct);

    // The one read-change-write. The file is read once, inside the lock, and a file that cannot be read
    // fails the save instead of being written over from defaults. The change says whether it changed
    // anything; when not, the file is left alone (no file is created for nothing).
    private async Task UpdateAsync(Func<JsonObject, bool> change, bool replaceUnusableFile, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var document = await ReadExistingObjectAsync(ct).ConfigureAwait(false);
            if (document is null)
            {
                if (!replaceUnusableFile)
                {
                    throw new InvalidDataException($"The settings file '{path}' cannot be used; only a channel switch may replace it.");
                }

                document = new JsonObject();
            }

            if (!change(document)) return;

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, document.ToJsonString(Indented), ct).ConfigureAwait(false);
            await MoveIntoPlaceAsync(temp, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // Another process may hold the file a moment (antivirus, the installed Studio reading it): Windows then refuses
    // to replace it, with UnauthorizedAccessException even when the reader shares delete. Tried a few times; when it
    // still fails, the original error is thrown and the temp file is removed.
    private async Task MoveIntoPlaceAsync(string temp, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < Attempts && await WaitAsync(attempt, ct).ConfigureAwait(false))
                    continue;

                TryDelete(temp);
                throw;
            }
        }
    }

    // The whole file, tried again while another process holds it without sharing read.
    private async Task<string> ReadTextAsync(CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            }
            catch (IOException ex) when (IsSharingViolation(ex) && attempt < Attempts)
            {
                await RetryWait(attempt, ct).ConfigureAwait(false);
            }
        }
    }

    // False when the wait was cancelled: the caller then gives up with its own error, not a cancel.
    private async Task<bool> WaitAsync(int attempt, CancellationToken ct)
    {
        try
        {
            await RetryWait(attempt, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // ERROR_SHARING_VIOLATION (32) and ERROR_LOCK_VIOLATION (33).
    private static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A stray temp file is overwritten by the next save.
        }
    }

    private static UpdateChannel? ReadChannel(JsonObject document)
    {
        if (document[ChannelKey] is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return null;
        }

        return Enum.TryParse<UpdateChannel>(text, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
    }

    // Exact names only: Enum.TryParse would also take "1" or "Sfw, Nsfw" and turn them into a mode.
    private static T ReadEnum<T>(JsonObject document, string key, T missing, T unusable) where T : struct, Enum
    {
        if (!document.ContainsKey(key)) return missing;

        return document[key] is JsonValue value && value.TryGetValue<string>(out var text)
            && Enum.GetNames<T>().Contains(text, StringComparer.Ordinal)
            ? Enum.Parse<T>(text)
            : unusable;
    }

    private static bool ReadFlag(JsonObject document, string key, bool unusable = false) =>
        document[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : unusable;

    // A whole number from 1 to 4; anything else, also 2.0 or "3", is the default, never a reset.
    private static int ReadDownloadsAtOnce(JsonObject document) =>
        document[DownloadsAtOnceKey] is JsonValue value
        && value.GetValueKind() == JsonValueKind.Number
        && value.TryGetValue<int>(out var count)
        && count is >= StudioSettings.MinDownloadsAtOnce and <= StudioSettings.MaxDownloadsAtOnce
            ? count
            : StudioSettings.DefaultDownloadsAtOnce;

    private static string? ReadText(JsonObject document, string key) =>
        document[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static ImportedSettings ReadImported(JsonObject document) => new(
        ReadList<FolderSetting>(document, LoraFoldersKey),
        ReadList<FolderSetting>(document, GalleryFoldersKey),
        ReadList<BaseModelFolderSetting>(document, BaseModelFoldersKey),
        ReadText(document, DatasetStoragePathKey),
        ReadList<DatasetCategorySetting>(document, DatasetCategoriesKey),
        ReadText(document, CivitaiApiKeyProtectedKey),
        ReadText(document, HuggingfaceApiKeyProtectedKey));

    // Like ReadEnum, per key: anything but a list of whole entries is null, never a reset, and the
    // other keys are read as usual.
    private static IReadOnlyList<T>? ReadList<T>(JsonObject document, string key) where T : class
    {
        if (document[key] is not JsonArray array) return null;

        try
        {
            var items = array.Deserialize<List<T>>(ListOptions);
            // The nullable annotations reach the entries' fields, not the entries: [null] is checked here.
            return items is null || items.Any(item => item is null) ? null : items;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Field by field, unlike Browse Civitai's filter: each choice shows something sensible on its own, so a grouping a later
    // build adds does not cost this one's user the sort order. Never a reset.
    private static GalleryViewSetting ReadGalleryView(JsonObject document)
    {
        var defaults = GalleryViewSetting.Default;
        if (document[GalleryViewKey] is not JsonObject view) return defaults;

        try
        {
            return new GalleryViewSetting(
                ReadEnum(view, GallerySortKey, missing: defaults.Sort, unusable: defaults.Sort),
                ReadEnum(view, GalleryDateKey, missing: defaults.Date, unusable: defaults.Date),
                ReadEnum(view, GalleryGroupKey, missing: defaults.Group, unusable: defaults.Group),
                ReadEnum(view, GalleryKindsKey, missing: defaults.Kinds, unusable: defaults.Kinds),
                ReadFlag(view, GallerySubFoldersKey, unusable: defaults.IncludeSubFolders),
                ReadFlag(view, GalleryFavoritesOnlyKey, unusable: defaults.FavoritesOnly),
                // A number that is none of the slider's steps becomes the nearest one.
                view[GalleryTileSizeKey] is JsonValue size && size.GetValueKind() == JsonValueKind.Number && size.TryGetValue<int>(out var px)
                    ? px
                    : defaults.TileSize);
        }
        catch (ArgumentException)
        {
            // A choice that is there twice: the object throws at its first use.
            return defaults;
        }
    }

    // Part by part, like the Gallery's toolbar. Never a reset.
    private static CaptionDialogSetting ReadCaptionDialog(JsonObject document)
    {
        var defaults = CaptionDialogSetting.Default;
        if (document[CaptionDialogKey] is not JsonObject dialog) return defaults;

        try
        {
            var instruction = ReadText(dialog, CaptionInstructionKey);
            return new CaptionDialogSetting(
                instruction ?? defaults.Instruction,
                Words(dialog, CaptionMostWordsKey) ?? (instruction is null ? defaults.MostWords : null), // Saved without a limit.
                ReadText(dialog, CaptionLeaveOutKey) ?? defaults.LeaveOut)
            {
                Own = ReadText(dialog, CaptionOwnKey),
                OwnMostWords = Words(dialog, CaptionOwnMostWordsKey),
                OwnLeaveOut = ReadText(dialog, CaptionOwnLeaveOutKey),
                OwnPreset = ReadText(dialog, CaptionOwnPresetKey),
                Other = dialog[CaptionOtherKey] is JsonObject other && ReadText(other, CaptionInstructionKey) is { } text && !string.IsNullOrWhiteSpace(text)
                    ? new KeptCaption(text, Words(other, CaptionMostWordsKey), ReadText(other, CaptionLeaveOutKey) ?? "", ReadText(other, CaptionOtherFromKey)) : null,
                Preset = ReadText(dialog, CaptionPresetKey),
                PlainMostWords = Words(dialog, CaptionPlainMostWordsKey),
                PlainIsTyped = dialog[CaptionPlainIsTypedKey] is JsonValue typed && typed.TryGetValue<bool>(out var isTyped) ? isTyped : null,
                PlainLeaveOut = ReadText(dialog, CaptionPlainLeaveOutKey),
            };

            static int? Words(JsonObject from, string key) => from[key] is JsonValue most && most.GetValueKind() == JsonValueKind.Number && most.TryGetValue<int>(out var words) && words > 0 ? words : null;
        }
        catch (ArgumentException)
        {
            // A part that is there twice: the object throws at its first use.
            return defaults;
        }
    }

    // Entry by entry: one nobody can read does not cost the others, and stays in the file when they are saved. A list that is no list has none.
    private static (IReadOnlyList<CaptionPreset> Presets, IReadOnlyList<JsonNode?> Unread) ReadCaptionPresets(JsonObject document)
    {
        List<CaptionPreset> presets = [];
        List<JsonNode?> unread = [];
        foreach (var node in document[CaptionPresetsKey] as JsonArray ?? [])
        {
            if (Read(node) is { } preset && !presets.Any(p => string.Equals(p.Name.Trim(), preset.Name.Trim(), StringComparison.OrdinalIgnoreCase))) presets.Add(preset);
            else unread.Add(node?.DeepClone());
        }

        return (presets, unread);

        static CaptionPreset? Read(JsonNode? node)
        {
            try
            {
                return node.Deserialize<CaptionPreset>(ListOptions) is { MostWords: null or > 0 } preset && !string.IsNullOrWhiteSpace(preset.Name) && !string.IsNullOrWhiteSpace(preset.Instruction) ? preset : null;
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    // The whole filter or nothing: every field there and of its type (the strict options), every word and name a non-empty
    // text. Anything else is null (no saved filter), never a reset.
    private static BrowseFilterSetting? ReadBrowseFilter(JsonObject document)
    {
        if (document[BrowseCivitaiFilterKey] is not JsonObject filterObject) return null;

        try
        {
            return filterObject.Deserialize<BrowseFilterSetting>(ListOptions) is { } filter && IsReadable(filter) ? filter : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsReadable(BrowseFilterSetting filter) =>
        !string.IsNullOrEmpty(filter.Types) && !string.IsNullOrEmpty(filter.Sort) && !string.IsNullOrEmpty(filter.Period)
        && filter.BaseModels is not null && filter.BaseModels.All(name => !string.IsNullOrEmpty(name));

    // A list of names: every element a non-empty string, at least one. Anything else is null (no saved list), never a
    // reset, and never half a list.
    private static IReadOnlyList<string>? ReadNames(JsonObject document, string key)
    {
        if (document[key] is not JsonArray { Count: > 0 } array) return null;

        var names = new List<string>(array.Count);
        foreach (var element in array)
        {
            if (element is not JsonValue value || !value.TryGetValue<string>(out var name) || name.Length == 0)
                return null;

            names.Add(name);
        }

        return names;
    }

    private static JsonNode? ToNode<T>(IReadOnlyList<T>? list) =>
        list is null ? null : JsonSerializer.SerializeToNode(list, ListOptions);

    private static JsonNode? ToNode(string? text) => text is null ? null : JsonValue.Create(text);

    private static StudioSettings Defaults => new(UpdateChannel.Stable);

    // The current file's keys; a fresh object when there is no file; null when there is a file but it
    // is not a usable settings object (corrupt, a duplicate key, not an object).
    private async Task<JsonObject?> ReadExistingObjectAsync(CancellationToken ct)
    {
        if (!File.Exists(path)) return new JsonObject();

        try
        {
            if (JsonNode.Parse(await ReadTextAsync(ct).ConfigureAwait(false)) is JsonObject existing)
            {
                // JsonObject builds its key table on first use, and only then throws for a duplicate key.
                // Touch it here, inside the try, rather than in the caller.
                _ = existing.Count;
                return existing;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Corrupt. ArgumentException: a duplicate key. A file that cannot be read at all still
            // throws, and the save reports it.
        }

        return null;
    }
}
