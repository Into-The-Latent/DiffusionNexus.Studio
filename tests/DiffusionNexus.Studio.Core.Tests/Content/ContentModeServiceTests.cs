using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Content;

/// <summary>The app-wide SFW / NSFW mode and the mode Studio starts in, kept in the settings file.</summary>
public class ContentModeServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-studio-mode-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private void WriteFile(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, content);
    }

    private ContentModeService Create() => new(new JsonStudioSettingsStore(SettingsPath));

    private async Task<ContentModeService> LoadedAsync()
    {
        var service = Create();
        await service.LoadAsync();
        return service;
    }

    [Fact]
    public async Task Fresh_install_starts_in_sfw()
    {
        var service = await LoadedAsync();

        service.Mode.Should().Be(ContentMode.Sfw);
        service.StartMode.Should().Be(StartMode.AsLeft);
    }

    [Fact]
    public async Task As_left_starts_in_the_mode_it_was_left_in()
    {
        await (await LoadedAsync()).SetModeAsync(ContentMode.Nsfw);

        (await LoadedAsync()).Mode.Should().Be(ContentMode.Nsfw);
    }

    [Theory]
    [InlineData("Nsfw", "Sfw", ContentMode.Sfw)]
    [InlineData("Sfw", "Nsfw", ContentMode.Nsfw)]
    public async Task Start_setting_overrides_the_left_mode(string left, string start, ContentMode expected)
    {
        WriteFile($"{{\"contentMode\":\"{left}\",\"startMode\":\"{start}\"}}");

        (await LoadedAsync()).Mode.Should().Be(expected);
    }

    [Fact]
    public async Task Broken_content_mode_with_as_left_starts_in_sfw()
    {
        WriteFile("{\"startMode\":\"AsLeft\",\"contentMode\":\"Nope\"}");

        var service = await LoadedAsync();

        service.Mode.Should().Be(ContentMode.Sfw);
        service.StartMode.Should().Be(StartMode.AsLeft);
    }

    [Fact]
    public async Task Load_reads_the_file_once()
    {
        WriteFile("{\"contentMode\":\"Nsfw\"}");
        var service = await LoadedAsync();

        WriteFile("{\"contentMode\":\"Sfw\"}");
        await service.LoadAsync();

        service.Mode.Should().Be(ContentMode.Nsfw);
    }

    [Fact]
    public async Task Set_mode_raises_changed_once_and_saves()
    {
        var service = await LoadedAsync();
        var changed = 0;
        service.Changed += () => changed++;

        await service.SetModeAsync(ContentMode.Nsfw);
        await service.SetModeAsync(ContentMode.Nsfw);

        changed.Should().Be(1);
        (await new JsonStudioSettingsStore(SettingsPath).LoadAsync()).Settings.ContentMode.Should().Be(ContentMode.Nsfw);
    }

    [Fact]
    public async Task Set_start_mode_saves_and_raises_changed()
    {
        var service = await LoadedAsync();
        var changed = 0;
        service.Changed += () => changed++;

        await service.SetStartModeAsync(StartMode.Sfw);

        service.StartMode.Should().Be(StartMode.Sfw);
        changed.Should().Be(1);
        (await new JsonStudioSettingsStore(SettingsPath).LoadAsync()).Settings.StartMode.Should().Be(StartMode.Sfw);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_mode_for_this_run()
    {
        // A folder where the file should be: the write cannot replace it.
        Directory.CreateDirectory(SettingsPath);
        var service = await LoadedAsync();

        var act = () => service.SetModeAsync(ContentMode.Nsfw);

        await act.Should().NotThrowAsync();
        service.Mode.Should().Be(ContentMode.Nsfw);
    }

    [Fact]
    public async Task Leaving_sfw_start_still_remembers_the_mode()
    {
        // Start setting SFW, user switches to NSFW, then picks "As I left it": the next start is NSFW.
        WriteFile("{\"startMode\":\"Sfw\"}");
        var service = await LoadedAsync();
        await service.SetModeAsync(ContentMode.Nsfw);
        await service.SetStartModeAsync(StartMode.AsLeft);

        (await LoadedAsync()).Mode.Should().Be(ContentMode.Nsfw);
    }

    // Review round 1 of #10: a page rendered before the load finished must hear about the real mode.
    [Fact]
    public async Task Load_raises_changed_when_the_mode_is_not_the_default()
    {
        WriteFile("{\"contentMode\":\"Nsfw\"}");
        var service = Create();
        var changed = 0;
        service.Changed += () => changed++;

        await service.LoadAsync();

        changed.Should().Be(1);
    }

    [Fact]
    public async Task Load_of_the_defaults_raises_nothing()
    {
        var service = Create();
        var changed = 0;
        service.Changed += () => changed++;

        await service.LoadAsync();

        changed.Should().Be(0);
    }

    // Review round 2 of #10: a choice made while the file is still being read wins over the file.
    private sealed class SlowStore(StudioSettings onDisk) : IStudioSettingsStore
    {
        public TaskCompletionSource Release { get; } = new();

        public async Task<SettingsLoad> LoadAsync(CancellationToken ct = default)
        {
            await Release.Task;
            return new SettingsLoad(onDisk, WasReset: false);
        }

        public Task SaveChannelAsync(UpdateChannel channel, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveContentModeAsync(ContentMode mode, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveStartModeAsync(StartMode start, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveLegacyDatabasePathAsync(string? path, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveLoraViewerBaseModelsAsync(IReadOnlyList<string> baseModels, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveLoraViewerSortAsync(LoraSort sort, CancellationToken ct = default) => Task.CompletedTask;

        public Task SaveComparerViewAsync(DiffusionNexus.Studio.Core.Comparing.CompareLayout layout, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveComparerBarAsync(DiffusionNexus.Studio.Core.Comparing.CompareBar bar, CancellationToken ct = default) => Task.CompletedTask;

        public Task SaveEngineFolderAsync(string? path, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveCaptionDialogAsync(CaptionDialogSetting setting, CancellationToken ct = default) => Task.CompletedTask;

        public Task SaveGalleryLayoutAsync(GalleryLayout layout, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveGalleryViewAsync(GalleryViewSetting view, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveBrowseCivitaiFilterAsync(BrowseFilterSetting filter, CancellationToken ct = default) => Task.CompletedTask;

        public Task SaveDatasetsFlattenedAsync(bool flattened, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<InstallationSetting>> EditInstallationsAsync(Func<IReadOnlyList<InstallationSetting>, IReadOnlyList<InstallationSetting>?> edit, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CaptionPreset>> EditCaptionPresetsAsync(Func<IReadOnlyList<CaptionPreset>, IReadOnlyList<CaptionPreset>?> edit, Func<CaptionDialogSetting, IReadOnlyList<CaptionPreset>, CaptionDialogSetting>? follow = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveOldInstallationsSettledAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task SaveAiToolkitFolderAsync(string path, CancellationToken ct = default) => Task.CompletedTask;

        public Task SaveDatasetFolderAsync(string path, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<FolderSetting>> EditLoraFoldersAsync(
            Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<FolderSetting>>([]);
        public Task<IReadOnlyList<BaseModelFolderSetting>> EditBaseModelFoldersAsync(
            Func<IReadOnlyList<BaseModelFolderSetting>, IReadOnlyList<BaseModelFolderSetting>?> edit, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BaseModelFolderSetting>>([]);
        public Task<IReadOnlyList<FolderSetting>> EditGalleryFoldersAsync(
            Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<FolderSetting>>([]);
        public Task SaveLoraDownloadFolderAsync(string? path, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveLoraSortAsync(bool byBaseModel, bool byCategory, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveDownloadsAtOnceAsync(int count, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveCivitaiApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveHuggingfaceApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<string>> SaveImportedIfAbsentAsync(ImportedSettings settings, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Fact]
    public async Task A_switch_during_the_load_is_not_overwritten_by_the_file()
    {
        var store = new SlowStore(new StudioSettings(UpdateChannel.Stable, ContentMode: ContentMode.Nsfw));
        var service = new ContentModeService(store);

        var load = service.LoadAsync();
        await service.SetModeAsync(ContentMode.Sfw);
        store.Release.SetResult();
        await load;

        service.Mode.Should().Be(ContentMode.Sfw);
    }
}
