using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// An in-memory settings file for the Settings section and the LoRA Viewer: the test sets what a load answers and counts
/// loads and saves. The channel, the sidebar, the modes and the import's save are not supported here.
/// </summary>
internal sealed class FakeStudioSettingsStore : IStudioSettingsStore
{
    // Volatile: a save that ends after the page was left writes it on another thread than the test reads it on.
    private volatile StudioSettings _settings = new(UpdateChannel.Stable);

    public StudioSettings Settings
    {
        get => _settings;
        set => _settings = value;
    }

    /// <summary>When set, <see cref="LoadAsync"/> throws it.</summary>
    public Exception? LoadError { get; set; }

    /// <summary>A load answers defaults and that nothing could be read, as the real store does for a file another program holds.</summary>
    public bool IsUnread { get; set; }

    public int LoadCalls { get; private set; }

    /// <summary>
    /// When set, a load waits for it; the load's token cancels the wait, as the real store's read stops. A test makes it
    /// with <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/>, so nothing runs inside its call.
    /// </summary>
    public TaskCompletionSource? LoadGate { get; set; }

    /// <summary>
    /// When set, every supported save throws it and changes nothing.
    /// </summary>
    public Exception? SaveError { get; set; }

    /// <summary>Every path saved, in order; null for a removed key.</summary>
    public List<string?> SavedPaths { get; } = [];

    /// <summary>Every base-model filter saved, in order; an empty list removed the key.</summary>
    public List<IReadOnlyList<string>> SavedBaseModels { get; } = [];

    /// <summary>Every sort order saved, in order.</summary>
    public List<LoraSort> SavedSorts { get; } = [];

    public Task<SettingsLoad> LoadAsync(CancellationToken ct = default)
    {
        LoadCalls++;
        return LoadGate is { } gate ? LoadAfterAsync(gate, ct) : Load();
    }

    private async Task<SettingsLoad> LoadAfterAsync(TaskCompletionSource gate, CancellationToken ct)
    {
        await gate.Task.WaitAsync(ct);
        return await Load();
    }

    private Task<SettingsLoad> Load() =>
        IsUnread ? Task.FromResult(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true, IsUnread: true))
        : LoadError is null
            ? Task.FromResult(new SettingsLoad(Settings, WasReset: false))
            : Task.FromException<SettingsLoad>(LoadError);

    public Task SaveLegacyDatabasePathAsync(string? path, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        SavedPaths.Add(path);
        Settings = Settings with { LegacyDatabasePath = path };
        return Task.CompletedTask;
    }

    // A copy, as the file would hold it; an empty list removes the key and an empty name is refused, as the real store
    // does.
    public Task SaveLoraViewerBaseModelsAsync(IReadOnlyList<string> baseModels, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        if (baseModels.Any(string.IsNullOrEmpty)) throw new ArgumentException("A base model name is null or empty.", nameof(baseModels));
        IReadOnlyList<string> saved = [.. baseModels];
        return SaveGate is { } gate ? WriteBaseModelsAfterAsync(gate, saved, ct) : WriteBaseModels(saved);
    }

    /// <summary>
    /// When set, a save of the viewer's filter or sort order takes its value at once and writes it only after it, as the
    /// real store's write takes a moment; the save's token cancels the wait. Made with
    /// <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/>, like <see cref="LoadGate"/>.
    /// </summary>
    public TaskCompletionSource? SaveGate { get; set; }

    private async Task WriteBaseModelsAfterAsync(TaskCompletionSource gate, IReadOnlyList<string> saved, CancellationToken ct)
    {
        await gate.Task.WaitAsync(ct);
        await WriteBaseModels(saved);
    }

    private Task WriteBaseModels(IReadOnlyList<string> saved)
    {
        SavedBaseModels.Add(saved);
        Settings = Settings with { LoraViewerBaseModels = saved.Count == 0 ? null : saved };
        return Task.CompletedTask;
    }

    public async Task SaveLoraViewerSortAsync(LoraSort sort, CancellationToken ct = default)
    {
        if (SaveError is not null)
            throw SaveError;

        if (SaveGate is { } gate)
            await gate.Task.WaitAsync(ct);

        SavedSorts.Add(sort);
        Settings = Settings with { LoraViewerSort = sort };
    }

    /// <summary>Every layout of the Gallery saved, in order.</summary>
    public List<GalleryLayout> SavedLayouts { get; } = [];

    public async Task SaveGalleryLayoutAsync(GalleryLayout layout, CancellationToken ct = default)
    {
        if (SaveError is not null)
            throw SaveError;

        if (SaveGate is { } gate)
            await gate.Task.WaitAsync(ct);

        SavedLayouts.Add(layout);
        Settings = Settings with { GalleryLayout = layout };
    }

    /// <summary>Every view of the Image Comparer saved, in order.</summary>
    public List<CompareLayout> SavedComparerViews { get; } = [];

    public Task SaveComparerViewAsync(CompareLayout layout, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        SavedComparerViews.Add(layout);
        Settings = Settings with { ComparerView = layout };
        return Task.CompletedTask;
    }

    /// <summary>What the Image Comparer's bar did at each save, in order.</summary>
    public List<CompareBar> SavedComparerBars { get; } = [];

    public Task SaveComparerBarAsync(CompareBar bar, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        SavedComparerBars.Add(bar);
        Settings = Settings with { ComparerBar = bar };
        return Task.CompletedTask;
    }

    public Task SaveEngineFolderAsync(string? path, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        Settings = Settings with { EngineFolder = path };
        return Task.CompletedTask;
    }

    /// <summary>What the caption dialog was left at, at each save, in order.</summary>
    public List<CaptionDialogSetting> SavedCaptionDialogs { get; } = [];

    public Task SaveCaptionDialogAsync(CaptionDialogSetting setting, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        SavedCaptionDialogs.Add(setting);
        Settings = Settings with { CaptionDialog = setting };
        return Task.CompletedTask;
    }

    /// <summary>What the Gallery's toolbar held at each save, in order.</summary>
    public List<GalleryViewSetting> SavedGalleryViews { get; } = [];

    public async Task SaveGalleryViewAsync(GalleryViewSetting view, CancellationToken ct = default)
    {
        if (SaveError is not null)
            throw SaveError;

        if (SaveGate is { } gate)
            await gate.Task.WaitAsync(ct);

        SavedGalleryViews.Add(view);
        Settings = Settings with { GalleryView = view };
    }

    /// <summary>Every Browse Civitai filter saved, in order.</summary>
    public List<BrowseFilterSetting> SavedBrowseFilters { get; } = [];

    public async Task SaveBrowseCivitaiFilterAsync(BrowseFilterSetting filter, CancellationToken ct = default)
    {
        if (SaveError is not null)
            throw SaveError;

        if (SaveGate is { } gate)
            await gate.Task.WaitAsync(ct);

        SavedBrowseFilters.Add(filter);
        Settings = Settings with { BrowseCivitaiFilter = filter };
    }

    public Task SaveDatasetsFlattenedAsync(bool flattened, CancellationToken ct = default) =>
        Save(Settings with { DatasetsFlattened = flattened });

    public async Task<IReadOnlyList<InstallationSetting>> EditInstallationsAsync(
        Func<IReadOnlyList<InstallationSetting>, IReadOnlyList<InstallationSetting>?> edit, CancellationToken ct = default)
    {
        IReadOnlyList<InstallationSetting> after = [];
        await SaveAfterGate(settings =>
        {
            var next = edit(settings.Installations);
            after = next is null ? settings.Installations : [.. next];
            return next is null ? null : settings with { Installations = after };
        }, "installations", ct);
        return after;
    }

    public async Task<IReadOnlyList<CaptionPreset>> EditCaptionPresetsAsync(
        Func<IReadOnlyList<CaptionPreset>, IReadOnlyList<CaptionPreset>?> edit, Func<CaptionDialogSetting, IReadOnlyList<CaptionPreset>, CaptionDialogSetting>? follow = null, CancellationToken ct = default)
    {
        IReadOnlyList<CaptionPreset> after = [];
        await SaveAfterGate(settings =>
        {
            var next = edit(settings.CaptionPresets);
            after = next is null ? settings.CaptionPresets : [.. next];
            return next is null ? null : settings with { CaptionPresets = after, CaptionDialog = follow?.Invoke(settings.CaptionDialog, settings.CaptionPresets) ?? settings.CaptionDialog };
        }, "captionPresets", ct);
        return after;
    }

    public Task SaveOldInstallationsSettledAsync(CancellationToken ct = default) => Save(Settings with { OldInstallationsSettled = true });

    public Task SaveAiToolkitFolderAsync(string path, CancellationToken ct = default) => Save(Settings with { AiToolkitFolder = path });

    public Task SaveDatasetFolderAsync(string path, CancellationToken ct = default) =>
        Save(Settings with { Imported = Settings.Imported with { DatasetStoragePath = path } });

    // The Settings page's folders, folder rule and keys (#42). The edits work on the list as it is after the gate, as the real
    // store reads the file under its lock; a null path is refused as there.
    public async Task<IReadOnlyList<FolderSetting>> EditLoraFoldersAsync(
        Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default)
    {
        IReadOnlyList<FolderSetting> after = [];
        await SaveAfterGate(settings =>
        {
            var current = settings.Imported.LoraFolders ?? [];
            if (edit(current) is not { } next)
            {
                after = current;
                return null;
            }

            if (next.Any(folder => folder.Path is null)) throw new ArgumentException("A folder path is null.", nameof(edit));
            after = [.. next];
            return settings with { Imported = settings.Imported with { LoraFolders = after } };
        }, "loraFolders", ct);
        return after;
    }

    public async Task<IReadOnlyList<BaseModelFolderSetting>> EditBaseModelFoldersAsync(
        Func<IReadOnlyList<BaseModelFolderSetting>, IReadOnlyList<BaseModelFolderSetting>?> edit, CancellationToken ct = default)
    {
        IReadOnlyList<BaseModelFolderSetting> after = [];
        await SaveAfterGate(settings =>
        {
            var current = settings.Imported.BaseModelFolders ?? [];
            if (edit(current) is not { } next)
            {
                after = current;
                return null;
            }

            if (next.Any(folder => folder.Path is null)) throw new ArgumentException("A folder path is null.", nameof(edit));
            after = [.. next];
            return settings with { Imported = settings.Imported with { BaseModelFolders = after } };
        }, "baseModelFolders", ct);
        return after;
    }

    public async Task<IReadOnlyList<FolderSetting>> EditGalleryFoldersAsync(
        Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default)
    {
        IReadOnlyList<FolderSetting> after = [];
        await SaveAfterGate(settings =>
        {
            var current = settings.Imported.GalleryFolders ?? [];
            if (edit(current) is not { } next)
            {
                after = current;
                return null;
            }

            if (next.Any(folder => folder.Path is null)) throw new ArgumentException("A folder path is null.", nameof(edit));
            after = [.. next];
            return settings with { Imported = settings.Imported with { GalleryFolders = after } };
        }, "galleryFolders", ct);
        return after;
    }

    public Task SaveLoraDownloadFolderAsync(string? path, CancellationToken ct = default) =>
        SaveAfterGate(settings => settings with { LoraDownloadFolder = path }, "loraDownloadFolder", ct);

    public Task SaveLoraSortAsync(bool byBaseModel, bool byCategory, CancellationToken ct = default) =>
        SaveAfterGate(settings => settings with { LoraSortByBaseModel = byBaseModel, LoraSortByCategory = byCategory }, "loraSort", ct);

    public Task SaveCivitaiApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) =>
        SaveAfterGate(settings => settings with { Imported = settings.Imported with { CivitaiApiKeyProtected = protectedText } }, "civitaiApiKeyProtected", ct);

    public Task SaveHuggingfaceApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) =>
        SaveAfterGate(settings => settings with { Imported = settings.Imported with { HuggingfaceApiKeyProtected = protectedText } }, "huggingfaceApiKeyProtected", ct);

    public Task SaveDownloadsAtOnceAsync(int count, CancellationToken ct = default) =>
        SaveAfterGate(settings => settings with { DownloadsAtOnce = count }, "downloadsAtOnce", ct);

    /// <summary>The keys the saves of #42 and #43 wrote, in order, one entry per save.</summary>
    public List<string> SavedKeys { get; } = [];

    private int _savesAtTheGate;

    /// <summary>How many saves of #42, #43 and #73 have come to <see cref="SaveGate"/>.</summary>
    public int SavesAtTheGate => Volatile.Read(ref _savesAtTheGate);

    /// <summary>
    /// When set, one of these saves that is cancelled at <see cref="SaveGate"/> throws it instead of the cancel, as the real
    /// store does when a retry of its move is cancelled.
    /// </summary>
    public Exception? CancelledSaveError { get; set; }

    // The change is applied to the settings as they are when the write happens, after the gate, as the real store reads
    // the file again under its lock: two saves that overlap both land.
    // A change that answers null writes nothing and is not counted.
    private async Task SaveAfterGate(Func<StudioSettings, StudioSettings?> change, string key, CancellationToken ct)
    {
        if (SaveError is not null)
            throw SaveError;

        if (SaveGate is { } gate)
        {
            Interlocked.Increment(ref _savesAtTheGate);
            try
            {
                await gate.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException) when (CancelledSaveError is not null)
            {
                throw CancelledSaveError;
            }
        }

        if (change(Settings) is not { } changed) return;

        SavedKeys.Add(key);
        Settings = changed;
    }

    private Task Save(StudioSettings settings)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        Settings = settings;
        return Task.CompletedTask;
    }

    public Task SaveChannelAsync(UpdateChannel channel, CancellationToken ct = default) => throw new NotSupportedException();

    public Task SaveSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default) => throw new NotSupportedException();

    public Task SaveContentModeAsync(DiffusionNexus.Studio.Core.Content.ContentMode mode, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task SaveStartModeAsync(DiffusionNexus.Studio.Core.Content.StartMode start, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<string>> SaveImportedIfAbsentAsync(ImportedSettings settings, CancellationToken ct = default) =>
        throw new NotSupportedException();
}
