using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// An in-memory settings file for the Settings section and the LoRA Viewer: the test sets what a load answers and counts
/// loads and saves. Only the old database's path (the section) and the viewer's base-model filter are saved here.
/// </summary>
internal sealed class FakeStudioSettingsStore : IStudioSettingsStore
{
    public StudioSettings Settings { get; set; } = new(UpdateChannel.Stable);

    /// <summary>When set, <see cref="LoadAsync"/> throws it.</summary>
    public Exception? LoadError { get; set; }

    public int LoadCalls { get; private set; }

    /// <summary>
    /// When set, <see cref="SaveLegacyDatabasePathAsync"/> and <see cref="SaveLoraViewerBaseModelsAsync"/> throw it and
    /// change nothing.
    /// </summary>
    public Exception? SaveError { get; set; }

    /// <summary>Every path saved, in order; null for a removed key.</summary>
    public List<string?> SavedPaths { get; } = [];

    /// <summary>Every base-model filter saved, in order; an empty list removed the key.</summary>
    public List<IReadOnlyList<string>> SavedBaseModels { get; } = [];

    public Task<SettingsLoad> LoadAsync(CancellationToken ct = default)
    {
        LoadCalls++;
        return LoadError is null
            ? Task.FromResult(new SettingsLoad(Settings, WasReset: false))
            : Task.FromException<SettingsLoad>(LoadError);
    }

    public Task SaveLegacyDatabasePathAsync(string? path, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        SavedPaths.Add(path);
        Settings = Settings with { LegacyDatabasePath = path };
        return Task.CompletedTask;
    }

    // A copy, as the file would hold it; an empty list removes the key, as the real store does.
    public Task SaveLoraViewerBaseModelsAsync(IReadOnlyList<string> baseModels, CancellationToken ct = default)
    {
        if (SaveError is not null)
            return Task.FromException(SaveError);

        IReadOnlyList<string> saved = [.. baseModels];
        SavedBaseModels.Add(saved);
        Settings = Settings with { LoraViewerBaseModels = saved.Count == 0 ? null : saved };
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
