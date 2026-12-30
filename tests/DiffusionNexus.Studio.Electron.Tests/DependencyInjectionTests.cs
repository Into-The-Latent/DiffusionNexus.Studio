using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Electron.Mockups;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Updates;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Core.Content;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests;

/// <summary>
/// The container the app runs, built the way Program.cs builds it. Every bUnit fixture registers
/// its own fakes, so without this a missing registration leaves the suite green while the app
/// throws on its first page.
/// </summary>
public class DependencyInjectionTests
{
    /// <summary>Every service a page injects. Add a type here when a page starts injecting it.</summary>
    public static TheoryData<Type> PageServices => new()
    {
        typeof(IUpdateChannelService),
        typeof(UpdaterLog),
        typeof(DiffusionNexus.Studio.Electron.Services.Console.UncaughtErrors),
        typeof(DiffusionNexus.Studio.Electron.Services.Console.SdkLog),
        typeof(AppUpdateChecker),
        typeof(IShellSettings),
        typeof(IContentModeService),
        typeof(SearchIndex),
        typeof(PageSearch),
        typeof(WindowFocus),
        typeof(DiffusionNexus.Studio.Electron.Services.Viewer.IClipboard),
        typeof(DiffusionNexus.Studio.Electron.Services.Viewer.ViewerSessions),
        typeof(DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost),
        typeof(DiffusionNexus.Studio.Electron.Services.Viewer.IViewerWindowHost),
        typeof(ILoraLibrary),
        typeof(DiffusionNexus.Studio.Electron.Services.Library.ILoraCardList),
        typeof(ILegacyImportService),
        typeof(IStudioDatabase),
        typeof(IDesktopShell),
        typeof(IStudioSettingsStore),
        typeof(DiffusionNexus.Studio.Electron.Services.Datasets.IDatasetList),
        typeof(DiffusionNexus.Studio.Electron.Services.Datasets.DatasetMediaKeys),
        typeof(DiffusionNexus.Studio.Electron.Services.Datasets.DatasetPreviews),
        typeof(DiffusionNexus.Studio.Core.Datasets.DatasetReader),
        typeof(DiffusionNexus.Studio.Core.Datasets.DatasetEditor),
        typeof(DiffusionNexus.Studio.Core.Datasets.DatasetImport),
        typeof(DiffusionNexus.Studio.Core.Datasets.DatasetExport),
        typeof(IApiKeys),
        typeof(IKeyProtector),
        typeof(DiffusionNexus.Studio.Electron.Services.Accounts.IApiKeyCheck),
        typeof(IFolderReachability),
        typeof(DiffusionNexus.Installer.SDK.Services.History.IInstallHistory),
        typeof(DiffusionNexus.Studio.Electron.Services.Installs.OwnInstallRuns),
        typeof(LoraFolderChanges),
        typeof(ModelFolderChanges),
        typeof(GalleryFolderChanges),
        typeof(DiffusionNexus.Studio.Electron.Services.Gallery.IGalleryList),
        typeof(DiffusionNexus.Studio.Electron.Services.Gallery.GallerySession),
        typeof(DiffusionNexus.Studio.Electron.Services.Gallery.IFileDrag),
        typeof(DiffusionNexus.Studio.Electron.Services.Gallery.DragPicture),
        typeof(IDownloads),
        typeof(DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist),
        typeof(IEngine),
        typeof(DiffusionNexus.Studio.Engine.Captions.ICaptionWriter),
        typeof(TimeProvider),
        typeof(DiffusionNexus.Studio.Downloads.Civitai.ICivitaiOffers),
        typeof(DiffusionNexus.Studio.Downloads.IFreeSpace),
        typeof(DiffusionNexus.Studio.Electron.Services.Downloads.DownloadPrompt),
        typeof(DiffusionNexus.Studio.Electron.Services.Downloads.DownloadsPanelState),
        typeof(StudioLog),
        typeof(LogFile),
        typeof(DiffusionNexus.Studio.Electron.Services.Console.ConsolePanelState),
        typeof(ILogger<DiffusionNexus.Studio.Electron.Components.Console.ConsoleDrawer>),
        typeof(DiffusionNexus.Studio.Electron.Services.Downloads.NewLoraMarks),
        typeof(DiffusionNexus.Studio.Electron.Services.Downloads.BrowseSession),
        typeof(DiffusionNexus.Studio.Civitai.ICivitaiBaseModelCatalog),
    };

    private sealed class FixedNavigation : Microsoft.AspNetCore.Components.NavigationManager
    {
        public FixedNavigation() => Initialize("http://localhost/", "http://localhost/");
    }

    private static ServiceProvider BuildAppContainer() => BuildAppContainer(out _);

    /// <param name="folder">The temp folder the container's files would go into.</param>
    /// <param name="configure">Registrations that take the place of the app's.</param>
    private static ServiceProvider BuildAppContainer(out string folder, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddStudioCore();

        // A temp path that nothing creates (no test here initializes the database), never Studio's real file.
        folder = Path.Combine(Path.GetTempPath(), $"dn-studio-di-{Guid.NewGuid():N}");
        services.AddStudioData(new StudioDataOptions(
            Path.Combine(folder, "studio.db"), Path.Combine(folder, "thumbnails"), Path.Combine(folder, "old", "Diffusion_Nexus-core.db")));

        services.AddStudioCivitai();
        services.AddStudioDownloads();
        services.AddStudioEngine();
        services.AddStudioHostServices();
        services.AddStudioMockups();

        // Blazor's own, registered by AddRazorComponents in the app.
        services.AddScoped<Microsoft.AspNetCore.Components.NavigationManager, FixedNavigation>();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    [Fact]
    public void The_mock_datasets_feed_the_search()
    {
        using var provider = BuildAppContainer();

        provider.GetRequiredService<SearchIndex>().Find("anime", ContentMode.Nsfw).Groups.Should().Contain(g => g.Kind == SearchKind.Datasets);
    }

    [Fact]
    public void The_datasets_and_the_loras_feed_the_search()
    {
        using var provider = BuildAppContainer();

        // Nothing reads the datasets or opens the library here, and each group says so. The Gallery and Civitai ask nothing
        // either: their one row each opens the page with the text (#76, #44).
        provider.GetRequiredService<SearchIndex>().Find("zzz", ContentMode.Nsfw).Groups.Select(g => (g.Kind, g.Message)).Should().Equal(
            (SearchKind.Datasets, "Loading datasets…"), (SearchKind.Loras, "Opening your library…"),
            (SearchKind.Gallery, null), (SearchKind.Civitai, null));
    }

    // Else a test run of the app shows the user's real history, and one day writes into it (#25).
    [Fact]
    public void With_a_data_folder_of_its_own_Studio_has_an_install_history_of_its_own()
    {
        using var provider = BuildAppContainer();

        provider.GetRequiredService<DiffusionNexus.Installer.SDK.Services.History.IInstallHistory>();

        var folder = provider.GetRequiredService<DiffusionNexus.Installer.SDK.Services.History.InstallHistoryOptions>().Folder;
        folder.Should().StartWith(Support.OwnDataFolder.Path);
        Directory.Exists(folder).Should().BeFalse("resolving it makes no folder");
    }

    // The two apps are told apart by this name, and the installer shows it (#131).
    [Fact]
    public void Studio_records_its_runs_under_its_own_name_and_tells_its_pages()
    {
        using var provider = BuildAppContainer();
        var app = provider.GetRequiredService<DiffusionNexus.Installer.SDK.Models.History.InstallRunApp>();
        (app.Name, app.Version).Should().Be(("DiffusionNexus Studio", AppVersion.Display));

        provider.GetRequiredService<DiffusionNexus.Installer.SDK.Services.History.IInstallHistory>()
            .Should().BeOfType<DiffusionNexus.Studio.Electron.Services.Installs.ToldInstallHistory>();
    }

    [Fact]
    public void The_library_database_resolves_without_touching_its_file()
    {
        using var provider = BuildAppContainer(out var folder);

        // Program.cs resolves it to start its opening in the background; resolving alone must not open anything.
        var database = provider.GetRequiredService<IStudioDatabase>();

        database.Status.Should().Be(DatabaseStatus.NotInitialized);
        Directory.Exists(folder).Should().BeFalse("resolving creates neither the folder nor the file");
    }

    [Fact]
    public void The_import_service_resolves_as_one_idle_singleton()
    {
        using var provider = BuildAppContainer();

        // Resolving reads nothing and starts nothing: the import runs only when a page starts it.
        var import = provider.GetRequiredService<ILegacyImportService>();

        import.Should().BeSameAs(provider.GetRequiredService<ILegacyImportService>());
        import.Current.Phase.Should().Be(ImportPhase.Idle);
    }

    [Fact]
    public void The_lora_library_resolves_as_one_singleton()
    {
        using var provider = BuildAppContainer();

        // Resolving opens nothing: each query makes its own context when a page calls it.
        var library = provider.GetRequiredService<ILoraLibrary>();

        library.Should().BeSameAs(provider.GetRequiredService<ILoraLibrary>());
    }

    // The import raises the event of the very instance the pages listen to.
    [Fact]
    public void The_gallery_marks_resolve_as_one_singleton()
    {
        using var provider = BuildAppContainer(out var folder);

        provider.GetRequiredService<IGalleryMarks>().Should().BeSameAs(provider.GetRequiredService<IGalleryMarks>());
        Directory.Exists(folder).Should().BeFalse("resolving opens nothing");
    }

    // #83: the first window that needs the tags reads them, nobody before.
    [Fact]
    public void The_gallery_tag_index_resolves_as_one_singleton_that_has_read_nothing()
    {
        var marks = new Support.FakeGalleryMarks();
        using var provider = BuildAppContainer(out _, s => s.AddSingleton<IGalleryMarks>(marks));

        var tags = provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.IGalleryTagIndex>();

        tags.Should().BeSameAs(provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.IGalleryTagIndex>());
        tags.Current.Should().BeSameAs(DiffusionNexus.Studio.Electron.Services.Gallery.GalleryTagsKnown.Nothing);
        (marks.AllTagsReads.Length, marks.Listeners).Should().Be((0, 0));
    }

    // #101: the first window that opens the Gallery makes it, and nothing is looked at before the files are read.
    [Fact]
    public void The_look_for_still_pictures_is_there_with_the_first_gallery_window_and_not_before()
    {
        var marks = new Support.FakeGalleryMarks();
        using var provider = BuildAppContainer(out var folder, s => s.AddSingleton<IGalleryMarks>(marks));
        provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.IGalleryList>();
        marks.Listeners.Should().Be(0);

        using var window = provider.CreateScope();
        window.ServiceProvider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.GallerySession>();
        using var second = provider.CreateScope();
        second.ServiceProvider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.GallerySession>();

        (marks.Listeners, marks.Reads).Should().Be((1, 0), "one for the whole app");
        provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.Tagging.IStillLook>()
            .Should().BeOfType<DiffusionNexus.Studio.Electron.Services.Gallery.Tagging.StillLook>();
        Directory.Exists(folder).Should().BeFalse();
    }

    // #82: neither the model nor ONNX Runtime is touched, and no folder is made for it.
    [Fact]
    public void The_picture_checks_resolve_as_one_idle_singleton()
    {
        using var provider = BuildAppContainer(out var folder);

        var checks = provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.Tagging.IPictureChecks>();

        checks.Should().BeSameAs(provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Gallery.Tagging.IPictureChecks>());
        checks.Current.IsRunning.Should().BeFalse();
        Directory.Exists(folder).Should().BeFalse();
        Directory.Exists(StudioPaths.ToolModelsFolder).Should().BeFalse();
    }

    [Fact]
    public void The_engine_resolves_as_one_idle_singleton()
    {
        using var provider = BuildAppContainer(out var folder);
        var hadInput = Directory.Exists(StudioPaths.EngineInputFolder);
        var hadCatalog = Directory.Exists(StudioPaths.CatalogFolder);

        var engine = provider.GetRequiredService<IEngine>();

        engine.Should().BeSameAs(provider.GetRequiredService<IEngine>());
        (engine.Current.Stage, engine.Current.Power).Should().Be((EngineStage.NotLooked, DiffusionNexus.Studio.Engine.Running.EnginePower.Off));
        Directory.Exists(folder).Should().BeFalse();
        Directory.Exists(StudioPaths.EngineInputFolder).Should().Be(hadInput);
        Directory.Exists(StudioPaths.CatalogFolder).Should().Be(hadCatalog, "the catalog is unpacked when the first question is asked");
    }

    [Fact]
    public void The_civitai_client_resolves_as_the_gateway_in_both_lanes()
    {
        using var provider = BuildAppContainer();

        // Resolving sends nothing: the gateway calls Civitai only when a page asks it something.
        provider.GetRequiredService<ICivitaiClient>().Should().BeOfType<CivitaiApiGateway>();
        provider.GetRequiredKeyedService<ICivitaiClient>("background").Should().BeOfType<CivitaiApiGateway>();
    }

    [Fact]
    public void The_downloads_run_on_the_installer_sdks_transfer()
    {
        using var provider = BuildAppContainer();

        provider.GetRequiredService<DiffusionNexus.Studio.Downloads.IFileTransport>().Should().BeOfType<DiffusionNexus.Studio.Downloads.SdkFileTransport>();
    }

    [Fact]
    public void The_download_queue_resolves_as_one_idle_singleton()
    {
        using var provider = BuildAppContainer();

        // Resolving reads no list and starts nothing: Program.cs starts it once the settings are loaded.
        var downloads = provider.GetRequiredService<IDownloads>();

        downloads.Should().BeSameAs(provider.GetRequiredService<IDownloads>());
        downloads.Current.Jobs.Should().BeEmpty();
    }

    [Fact]
    public void The_waitlist_resolves_as_one_idle_singleton()
    {
        using var provider = BuildAppContainer(out var folder);

        // Resolving reads no list, neither its own nor the old app's, and asks Civitai nothing: Program.cs starts it.
        var waitlist = provider.GetRequiredService<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>();

        waitlist.Should().BeSameAs(provider.GetRequiredService<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>());
        waitlist.Current.Entries.Should().BeEmpty();
        Directory.Exists(folder).Should().BeFalse();
    }

    // #51: Program.cs starts it. Made by anybody else, it must not follow the library, let alone ask Civitai for pictures.
    [Fact]
    public void The_copies_of_the_cards_pictures_resolve_as_one_idle_singleton()
    {
        var library = new Support.FakeLoraLibrary();
        using var provider = BuildAppContainer(out var folder, s => s.AddSingleton<ILoraLibrary>(library));

        var copies = provider.GetRequiredService<DiffusionNexus.Studio.Downloads.Civitai.ILoraPreviewCopies>();

        copies.Should().BeSameAs(provider.GetRequiredService<DiffusionNexus.Studio.Downloads.Civitai.ILoraPreviewCopies>());
        library.CardsChangedListeners.Should().Be(0);
        provider.GetRequiredService<StudioLog>().Lines.Should().BeEmpty();

        copies.Start();
        library.CardsChangedListeners.Should().Be(1);
        Directory.Exists(folder).Should().BeFalse("nothing is fetched before the library is open");
    }

    [Fact]
    public void The_desktop_shell_resolves_as_the_null_shell_outside_Electron()
    {
        using var provider = BuildAppContainer();

        // The test runner is not Electron: the shell's actions must do nothing instead of calling the bridge.
        provider.GetRequiredService<IDesktopShell>().Should().BeOfType<NullDesktopShell>();
    }

    [Fact]
    public void The_library_does_not_log_every_sql_command()
    {
        using var provider = BuildAppContainer();

        // One import runs tens of thousands of commands, and EF Core logs each at Information by default.
        var rules = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.Extensions.Logging.LoggerFilterOptions>>().Value.Rules;

        rules.Should().ContainSingle(r => r.CategoryName == "Microsoft.EntityFrameworkCore")
            .Which.LogLevel.Should().Be(Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    [Fact]
    public void The_web_server_does_not_log_every_picture_request()
    {
        using var provider = BuildAppContainer();

        // A grid of ~1,800 lazy pictures asks the picture endpoint once each, and ASP.NET Core logs about five lines per
        // request at Information by default.
        var rules = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.Extensions.Logging.LoggerFilterOptions>>().Value.Rules;

        rules.Should().ContainSingle(r => r.CategoryName == "Microsoft.AspNetCore")
            .Which.LogLevel.Should().Be(Microsoft.Extensions.Logging.LogLevel.Warning);

        // "Now listening on …" stays: no rule covers the host's lifetime category.
        rules.Should().NotContain(r => r.CategoryName != null
            && "Microsoft.Hosting.Lifetime".StartsWith(r.CategoryName, StringComparison.Ordinal));
    }

    // ---------- the Unified Console (#99) ----------

    // Only Program.cs starts the file. Every service there is, made and logging, and no background that could write later.
    [Fact]
    public async Task Resolving_every_service_and_logging_writes_no_log_file_and_makes_no_folder()
    {
        StudioPaths.LogsFolder.Should().StartWith(Support.OwnDataFolder.Path, "a mistake must not reach the folder of whoever runs the tests");
        await using var provider = BuildAppContainer(out var folder);
        await using (var scope = provider.CreateAsyncScope())
        {
            foreach (Type service in PageServices)
                scope.ServiceProvider.GetService(service).Should().NotBeNull();
        }

        provider.GetRequiredService<LogFile>().Folder.Should().Be(StudioPaths.LogsFolder);
        provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Console.UncaughtErrors>().Should().NotBeNull();
        provider.GetRequiredService<ILogger<DependencyInjectionTests>>().Error("An error, which the file would write at once");
        provider.GetRequiredService<LogFile>().Flush();
        provider.GetRequiredService<LogFile>().Background.Should().BeNull();

        provider.GetRequiredService<StudioLog>().Errors.Should().Be(1);
        await provider.DisposeAsync();
        Directory.Exists(StudioPaths.LogsFolder).Should().BeFalse();
        Directory.Exists(folder).Should().BeFalse();
    }

    [Fact]
    public void The_console_gets_studios_own_lines_from_debug_on_and_of_others_only_warnings()
    {
        using var provider = BuildAppContainer();
        var factory = provider.GetRequiredService<ILoggerFactory>();

        foreach (var category in new[] { "DiffusionNexus.Studio.Core.Thing", "Microsoft.AspNetCore.Thing", "Microsoft.EntityFrameworkCore.Thing", "Library.Thing", "Microsoft.Hosting.Lifetime" })
        {
            foreach (var level in new[] { LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error })
                factory.CreateLogger(category).Log(level, "x");
        }

        provider.GetRequiredService<StudioLog>().Lines.GroupBy(l => l.Source + l.Message.Split(' ')[0], l => l.Level).Select(g => string.Join(",", g)).Should().Equal(
            "Debug,Info,Warning,Error", "Warning,Error", "Warning,Error", "Warning,Error", "Info,Warning,Error");
    }

    // .NET's default listeners print on the caller's thread, one of them into Windows' event log.
    [Fact]
    public void Studios_own_lines_go_to_the_console_alone_and_the_frameworks_also_where_they_went()
    {
        var other = new OtherListener();
        var services = new ServiceCollection();
        services.AddStudioCore().AddStudioHostServices();
        services.AddSingleton<ILoggerProvider>(other);
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ILoggerFactory>();

        factory.CreateLogger("DiffusionNexus.Studio.Core.Thing").Error("ours", new IOException("name"));
        factory.CreateLogger("Microsoft.AspNetCore.Thing").LogError("theirs");

        other.Texts.Should().Equal("theirs");
        provider.GetRequiredService<StudioLog>().Lines.Should().HaveCount(2);
    }

    private sealed class OtherListener : ILoggerProvider, ILogger
    {
        public List<string> Texts { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Texts.Add(formatter(state, exception));

        public void Dispose()
        {
        }
    }

    // The key that is handed out is known to the very redactor the console uses.
    [Fact]
    public async Task A_key_of_the_apps_own_keys_never_gets_into_the_log()
    {
        // A key that was saved in an earlier run: only handing it out can tell the redactor.
        var store = new Support.FakeStudioSettingsStore();
        await using (var earlier = BuildAppContainer(out _, s => s.AddSingleton<IStudioSettingsStore>(store)))
            await earlier.GetRequiredService<IApiKeys>().SaveAsync(ApiKeyKind.Civitai, "made-up-key-123");
        using var provider = BuildAppContainer(out _, s => s.AddSingleton<IStudioSettingsStore>(store));

        var key = await provider.GetRequiredService<IApiKeys>().GetAsync(ApiKeyKind.Civitai);
        provider.GetRequiredService<ILogger<DependencyInjectionTests>>().Info("Asked", $"with {key}");

        key.Should().Be("made-up-key-123");
        provider.GetRequiredService<StudioLog>().Lines.Single().Detail.Should().Be("with ***");
        provider.GetServices<ILoggerProvider>().OfType<StudioLogProvider>().Should().ContainSingle();
    }

    // It holds a blank, so it is never sent; the app's own check tells the redactor all the same.
    [Fact]
    public async Task A_key_that_is_only_typed_never_gets_into_the_log()
    {
        using var provider = BuildAppContainer();

        await provider.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Accounts.IApiKeyCheck>().CheckAsync(ApiKeyKind.Civitai, "made-up typed key");
        provider.GetRequiredService<ILogger<DependencyInjectionTests>>().Info("Typed", "made-up typed key");

        provider.GetRequiredService<StudioLog>().Lines.Single().Detail.Should().Be("***");
    }

    [Theory]
    [MemberData(nameof(PageServices))]
    public void Host_services_the_pages_depend_on_resolve(Type service)
    {
        using var provider = BuildAppContainer();

        // In a scope, as a page resolves them (some, like DockedViewerHost, are per Blazor session).
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetService(service).Should().NotBeNull();
    }
}
