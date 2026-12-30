using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DiffusionNexus.Installer.SDK.Catalog;
using DiffusionNexus.Installer.SDK.Catalog.Updates;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.Hardware;
using DiffusionNexus.Installer.SDK.Services.Installation;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Engine.Machine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using InstallationOptions = DiffusionNexus.Installer.SDK.Services.InstallationOptions;
using SdkLogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Engine.Catalog;

/// <summary>All that Studio asks of the Installer SDK for its engine. An interface so the installation's tests install nothing.</summary>
internal interface IEngineSdk
{
    /// <summary>What belongs into the engine; null: the catalog Studio brought along does not say it.</summary>
    Task<EngineEntry?> EntryAsync(CancellationToken ct);

    bool HasGit { get; }

    bool NeedsVcRuntime { get; }

    /// <summary>Installs it into <paramref name="root"/>, without the model. A stop is an answer that says so, no exception.</summary>
    /// <param name="step">Before each of the SDK's steps, in its order, and once after the last.</param>
    /// <param name="row">What the SDK reports as done, skipped or failed.</param>
    /// <param name="line">What it and its programs print.</param>
    Task<InstallationResult> InstallAsync(
        EngineEntry entry, string root, Action<InstallationProgress> step, Action<InstallReportEntry> row, Action<SdkLogLevel, string> line, CancellationToken ct);

    /// <summary>
    /// The installation tells Git that the engine's folder is safe, in the user's own settings. This takes that line out again, and only that one. A failure
    /// is a line in the log: nothing depends on it.
    /// </summary>
    Task ForgetSafeDirectoryAsync(string comfyFolder, CancellationToken ct);
}

/// <summary>
/// The Installer SDK in a container of its own, so that nothing of it mixes with Studio's services. It is built when the first question is asked. The catalog
/// is the one Studio brings along, unpacked into Studio's own folder: reading the one the installer and the old app share could change it.
/// </summary>
internal sealed partial class EngineSdk : IEngineSdk, IDisposable
{
    internal static readonly Guid EntryId = new("450db240-24f8-4372-a16f-03a624c49b19");

    private readonly IProcessRunner _programs;
    private readonly string _catalogFolder;
    private readonly string? _checkout;
    private readonly Func<Stream> _archive, _manifest;
    private readonly ILogger _log;
    private readonly Lazy<ServiceProvider> _sdk;
    private (int Version, string Commit) _catalog;

    public EngineSdk(ProgramRunner programs, ILogger<EngineSdk> logger)
        : this(programs, StudioPaths.CatalogFolder, Environment.GetEnvironmentVariable("DIFFUSIONNEXUS_CATALOG_PATH"), Seed("catalog.zip"), Seed("manifest.json"), logger)
    {
    }

    /// <param name="checkout">A folder with a catalog to read instead, for a try before its release.</param>
    internal EngineSdk(
        IProcessRunner programs, string catalogFolder, string? checkout, Func<Stream> archive, Func<Stream> manifest, ILogger<EngineSdk>? logger = null)
    {
        (_programs, _catalogFolder, _checkout, _archive, _manifest) = (programs, catalogFolder, checkout, archive, manifest);
        _log = logger ?? NullLogger<EngineSdk>.Instance;
        _sdk = new Lazy<ServiceProvider>(Build);
    }

    /// <summary>One of the two files this build carries (Assets/Catalog).</summary>
    internal static Func<Stream> Seed(string name) =>
        () => typeof(EngineSdk).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is not in this build.");

    public bool HasGit => _sdk.Value.GetRequiredService<IGitService>().IsGitInstalled();

    public bool NeedsVcRuntime =>
        _sdk.Value.GetRequiredService<IVcRuntimeDetectionService>().Detect().State is VcRuntimeState.Missing or VcRuntimeState.Outdated;

    public async Task<EngineEntry?> EntryAsync(CancellationToken ct)
    {
        // Unpacking the catalog and reading its files is work for the disk: never on the caller's thread.
        return await Task.Run(async () =>
        {
            var catalog = _sdk.Value.GetRequiredService<ICatalog>();
            var entry = await catalog.GetWorkloadAsync(EntryId, ct).ConfigureAwait(false);
            var (version, commit) = catalog.Source.Kind == CatalogSourceKind.Override ? (0, "") : _catalog;
            if (entry is null)
            {
                _log.Warning($"This Studio brought no engine along (catalog v{version})",
                    LogText.List([catalog.Source.Path, .. catalog.Diagnostics.Select(d => d.ToString())]));
                return null;
            }

            var wheel = (await catalog.GetLamaCppWheelsAsync(ct).ConfigureAwait(false)).FirstOrDefault(w => w.Id == entry.SelectedLamaCppWheelId);
            return new EngineEntry(entry, wheel?.Url, wheel?.Name, version, commit, ModelSize.Of(entry));
        }, ct).ConfigureAwait(false);
    }

    public Task<InstallationResult> InstallAsync(
        EngineEntry entry, string root, Action<InstallationProgress> step, Action<InstallReportEntry> row, Action<SdkLogLevel, string> line, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);

        entry.Configuration.Paths.RootDirectory = root;
        var options = InstallationOptions.Default with
        {
            // The model comes through Studio's own download queue.
            ExcludedModelIds = [.. entry.Configuration.ModelDownloads.Select(m => m.Id)],
            ExcludedWorkflowIds = [.. entry.Configuration.Workflows.Select(w => w.Id)],
            CreateDesktopShortcut = false,
            CreateStartMenuShortcut = false,
            GenerateExtraModelPaths = false,
            VerboseLogging = true,
            ResolvedLlamaCppWheelUrl = entry.WheelUrl,
            ResolvedLlamaCppWheelName = entry.WheelName,
            OnReportRow = row,
        };
        return _sdk.Value.GetRequiredService<IInstallationOrchestrator>().InstallAsync(
            entry.Configuration, root, options,
            new Direct<InstallLogEntry>(e => line(e.Level, string.IsNullOrEmpty(e.Command) || e.Message.Contains(e.Command, StringComparison.Ordinal) ? e.Message : $"{e.Message} {e.Command}")),
            new Direct<InstallationProgress>(step), cancellationToken: ct);
    }

    public async Task ForgetSafeDirectoryAsync(string comfyFolder, CancellationToken ct)
    {
        try
        {
            // -z: a name may hold anything but a zero.
            var listed = await GitAsync("config --global -z --get-all safe.directory", ct).ConfigureAwait(false);
            if (!listed.IsSuccess) return;

            var mine = Normal(comfyFolder);
            foreach (var line in listed.StandardOutput.Split('\0').Where(l => Normal(l).Equals(mine, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal))
            {
                var done = await GitAsync($"config --global --fixed-value --unset-all safe.directory \"{line}\"", ct).ConfigureAwait(false);
                if (!done.IsSuccess) _log.Warning("The engine's line in Git's settings could not be taken out.", done.StandardError);
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // There is no Git on this PC, so there is no line of it either.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning("The engine's line in Git's settings could not be taken out.", exception: ex);
        }

        static string Normal(string folder) => folder.Replace('\\', '/').TrimEnd('/');
    }

    private Task<ProcessResult> GitAsync(string arguments, CancellationToken ct) =>
        _programs.RunAsync(new ProcessRunOptions
        {
            FileName = "git", Arguments = arguments, Timeout = TimeSpan.FromSeconds(30), OutputEncoding = new UTF8Encoding(false),
        }, ct);

    private ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_programs);
        services.AddSingleton<IGitService, GitService>();
        services.AddSingleton<IPythonService, PythonService>();
        services.AddInstallationServices();
        services.AddSingleton<IInstallationOrchestrator, InstallationOrchestrator>();

        _catalog = ReadManifest();
        var folder = $"v{_catalog.Version}-{_catalog.Commit[..Math.Min(12, _catalog.Commit.Length)]}";
        DeleteOthers(folder);
        services.AddDiffusionNexusCatalog(options =>
        {
            // One folder per catalog: the SDK unpacks over an older one only, so one that was taken back to a lower number would never arrive.
            options.InstalledCatalogPath = Path.Combine(_catalogFolder, folder);
            options.LocalOverridePath = _checkout;
            options.EmbeddedArchive = _archive;
            options.EmbeddedManifest = _manifest;
        });
        return services.BuildServiceProvider();
    }

    private (int Version, string Commit) ReadManifest()
    {
        using var stream = _manifest();
        using var manifest = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return (manifest.RootElement.TryGetProperty("catalogVersion", out var version) ? version.GetInt32() : 0,
            manifest.RootElement.TryGetProperty("commit", out var commit) ? commit.GetString() ?? "" : "");
    }

    // Those of other Studios. Only folders with such a name: this is the user's data folder.
    private void DeleteOthers(string mine)
    {
        if (!Directory.Exists(_catalogFolder)) return;

        try
        {
            foreach (var other in Directory.EnumerateDirectories(_catalogFolder).Where(d => CatalogName().IsMatch(Path.GetFileName(d)) && Path.GetFileName(d) != mine).ToList())
                Directory.Delete(other, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It lies there until the next time.
            _log.Debug("The catalog of an earlier Studio could not be deleted.", ex.Message);
        }
    }

    [GeneratedRegex("^v[0-9]+-[0-9a-f]{0,12}$")]
    private static partial Regex CatalogName();

    public void Dispose()
    {
        if (_sdk.IsValueCreated) _sdk.Value.Dispose();
    }

    /// <summary>In order and at once: <see cref="Progress{T}"/> posts each report on its own, and they would arrive shuffled.</summary>
    private sealed class Direct<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
