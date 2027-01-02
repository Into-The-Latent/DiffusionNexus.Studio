using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

public class UpdateChannelServiceTests
{
    private readonly FakeStore _store = new();
    private string? _environment;

    private UpdateChannelService Create() => new(_store, () => _environment);

    [Fact]
    public async Task Resolve_returns_the_saved_channel()
    {
        _store.Saved = new StudioSettings(UpdateChannel.Preview);
        var service = Create();

        (await service.ResolveAsync()).Should().Be(UpdateChannel.Preview);
        service.Channel.Should().Be(UpdateChannel.Preview);
        service.Source.Should().Be(ChannelSource.Settings);
    }

    [Fact]
    public async Task Environment_value_overrides_the_saved_channel()
    {
        _environment = "Preview";
        var service = Create();

        (await service.ResolveAsync()).Should().Be(UpdateChannel.Preview);
        service.Source.Should().Be(ChannelSource.Environment);
    }

    [Theory]
    [InlineData(" preview ")]
    [InlineData("PREVIEW")]
    public async Task Environment_value_is_trimmed_and_case_insensitive(string value)
    {
        _environment = value;
        var service = Create();

        (await service.ResolveAsync()).Should().Be(UpdateChannel.Preview);
        service.Source.Should().Be(ChannelSource.Environment);
        service.IgnoredEnvironmentValue.Should().BeNull();
    }

    [Fact]
    public async Task Unknown_environment_value_is_ignored_and_reported()
    {
        _store.Saved = new StudioSettings(UpdateChannel.Preview);
        _environment = "beta";
        var service = Create();

        (await service.ResolveAsync()).Should().Be(UpdateChannel.Preview);
        service.Source.Should().Be(ChannelSource.Settings);
        service.IgnoredEnvironmentValue.Should().Be("beta");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Empty_environment_value_counts_as_unset(string value)
    {
        _environment = value;
        var service = Create();

        (await service.ResolveAsync()).Should().Be(UpdateChannel.Stable);
        service.Source.Should().Be(ChannelSource.Settings);
        service.IgnoredEnvironmentValue.Should().BeNull();
    }

    [Fact]
    public async Task A_reset_settings_file_is_reported()
    {
        _store.Reset = true;
        var service = Create();

        await service.ResolveAsync();

        service.SettingsWereReset.Should().BeTrue();
    }

    [Fact]
    public async Task Switch_saves_then_changes_the_channel_and_raises_changed()
    {
        _store.Reset = true;
        var service = Create();
        await service.ResolveAsync();
        var changed = 0;
        service.Changed += () => changed++;

        await service.SwitchAsync(UpdateChannel.Preview);

        _store.Saved.Should().Be(new StudioSettings(UpdateChannel.Preview));
        service.Channel.Should().Be(UpdateChannel.Preview);
        service.SettingsWereReset.Should().BeFalse();
        changed.Should().Be(1);
    }

    // Slice 2: the channel and the sidebar state share one file.
    [Fact]
    public async Task Switch_keeps_the_sidebar_state()
    {
        _store.Saved = new StudioSettings(UpdateChannel.Stable, SidebarCollapsed: true);
        var service = Create();

        await service.SwitchAsync(UpdateChannel.Preview);

        _store.Saved.Should().Be(new StudioSettings(UpdateChannel.Preview, SidebarCollapsed: true));
    }

    [Fact]
    public async Task Switch_before_any_resolve_still_takes_effect()
    {
        var service = Create();

        await service.SwitchAsync(UpdateChannel.Preview);

        (await service.ResolveAsync()).Should().Be(UpdateChannel.Preview);
    }

    [Fact]
    public async Task Switch_that_fails_to_save_keeps_the_old_channel()
    {
        var service = Create();
        await service.ResolveAsync();
        var changed = 0;
        service.Changed += () => changed++;
        _store.SaveFailure = new IOException("disk full");

        var act = () => service.SwitchAsync(UpdateChannel.Preview);

        await act.Should().ThrowAsync<IOException>();
        service.Channel.Should().Be(UpdateChannel.Stable);
        changed.Should().Be(0);
    }

    [Fact]
    public async Task Switch_under_environment_override_throws()
    {
        _environment = "Preview";
        var service = Create();
        await service.ResolveAsync();

        var act = () => service.SwitchAsync(UpdateChannel.Stable);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _store.Saves.Should().Be(0);
    }

    [Fact]
    public async Task Resolve_loads_the_store_once()
    {
        var service = Create();

        await service.ResolveAsync();
        await service.ResolveAsync();

        _store.Loads.Should().Be(1);
    }

    [Fact]
    public void Before_the_first_resolve_the_channel_is_stable()
    {
        _store.Saved = new StudioSettings(UpdateChannel.Preview);

        Create().Channel.Should().Be(UpdateChannel.Stable);
    }

    private sealed class FakeStore : IStudioSettingsStore
    {
        public StudioSettings Saved { get; set; } = new(UpdateChannel.Stable);
        public bool Reset { get; set; }
        public Exception? SaveFailure { get; set; }
        public int Loads { get; private set; }
        public int Saves { get; private set; }

        public Task<SettingsLoad> LoadAsync(CancellationToken ct = default)
        {
            Loads++;
            return Task.FromResult(new SettingsLoad(Saved, Reset));
        }

        public Task SaveChannelAsync(UpdateChannel channel, CancellationToken ct = default)
        {
            Saves++;
            if (SaveFailure is not null) throw SaveFailure;
            Saved = Saved with { Channel = channel };
            return Task.CompletedTask;
        }

        public Task SaveSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the sidebar state.");

        public Task SaveContentModeAsync(DiffusionNexus.Studio.Core.Content.ContentMode mode, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the content mode.");

        public Task SaveStartModeAsync(DiffusionNexus.Studio.Core.Content.StartMode start, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the start mode.");

        public Task SaveLegacyDatabasePathAsync(string? path, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the legacy database path.");

        public Task SaveLoraViewerBaseModelsAsync(IReadOnlyList<string> baseModels, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the LoRA Viewer's filter.");

        public Task SaveLoraViewerSortAsync(LoraSort sort, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the LoRA Viewer's sort order.");

        public Task SaveComparerViewAsync(DiffusionNexus.Studio.Core.Comparing.CompareLayout layout, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the Image Comparer's view.");

        public Task SaveComparerBarAsync(DiffusionNexus.Studio.Core.Comparing.CompareBar bar, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the Image Comparer's bar.");

        public Task SaveEngineFolderAsync(string? path, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the engine's folder.");

        public Task SaveCaptionDialogAsync(CaptionDialogSetting setting, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the caption dialog.");

        public Task SaveGalleryLayoutAsync(GalleryLayout layout, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the Gallery's layout.");

        public Task SaveGalleryViewAsync(GalleryViewSetting view, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the Gallery's toolbar.");

        public Task SaveBrowseCivitaiFilterAsync(BrowseFilterSetting filter, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save Browse Civitai's filter.");

        public Task SaveDatasetsFlattenedAsync(bool flattened, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the LoRA Viewer's sort order.");

        public Task<IReadOnlyList<InstallationSetting>> EditInstallationsAsync(Func<IReadOnlyList<InstallationSetting>, IReadOnlyList<InstallationSetting>?> edit, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the installations.");

        public Task<IReadOnlyList<CaptionPreset>> EditCaptionPresetsAsync(Func<IReadOnlyList<CaptionPreset>, IReadOnlyList<CaptionPreset>?> edit, Func<CaptionDialogSetting, IReadOnlyList<CaptionPreset>, CaptionDialogSetting>? follow = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the caption presets.");

        public Task SaveOldInstallationsSettledAsync(CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the installations.");

        public Task SaveAiToolkitFolderAsync(string path, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the LoRA Viewer's sort order.");

        public Task SaveDatasetFolderAsync(string path, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the LoRA Viewer's sort order.");

        public Task<IReadOnlyList<string>> SaveImportedIfAbsentAsync(ImportedSettings settings, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save imported settings.");

        public Task<IReadOnlyList<FolderSetting>> EditLoraFoldersAsync(
            Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the LoRA folders.");

        public Task<IReadOnlyList<BaseModelFolderSetting>> EditBaseModelFoldersAsync(
            Func<IReadOnlyList<BaseModelFolderSetting>, IReadOnlyList<BaseModelFolderSetting>?> edit, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the model folders.");

        public Task<IReadOnlyList<FolderSetting>> EditGalleryFoldersAsync(
            Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the gallery folders.");

        public Task SaveLoraDownloadFolderAsync(string? path, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the download folder.");

        public Task SaveLoraSortAsync(bool byBaseModel, bool byCategory, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the folder rule.");

        public Task SaveDownloadsAtOnceAsync(int count, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save the downloads setting.");

        public Task SaveCivitaiApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save a key.");

        public Task SaveHuggingfaceApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default) =>
            throw new InvalidOperationException("The channel service must not save a key.");
    }
}
