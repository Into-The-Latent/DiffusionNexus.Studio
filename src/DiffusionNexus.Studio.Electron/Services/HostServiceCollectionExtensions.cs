using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services.Accounts;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Services.Library;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The host-owned half of the container: services the pages resolve that AddStudioCore does not
/// register. An extension method rather than loose statements in Program.cs, which no test can
/// reach, so DependencyInjectionTests covers exactly what the app runs.
/// </summary>
public static class HostServiceCollectionExtensions
{
    public static IServiceCollection AddStudioHostServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<UpdaterLog>();
        services.AddSingleton<IAppUpdaterShell, ElectronAppUpdaterShell>();
        services.AddSingleton<IAppReleaseFeed, GitHubAppReleaseFeed>();

        // A factory: the checker's optional pin path and answer limit are for tests, and the
        // container must not try to resolve a string or a TimeSpan for them.
        services.AddSingleton(sp => new AppUpdateChecker(
            sp.GetRequiredService<IUpdateChannelService>(),
            sp.GetRequiredService<IAppUpdaterShell>(),
            sp.GetRequiredService<UpdaterLog>(),
            sp.GetRequiredService<IAppReleaseFeed>(),
            logger: sp.GetRequiredService<ILogger<AppUpdateChecker>>()));

        // The one list of LoRA cards: the LoRA Viewer and the search read it. It goes out of date when the Settings page
        // changes the LoRA folders (#42).
        services.AddSingleton<LoraFolderChanges>();
        // The Settings page's model folder section raises it, so another instance of it reads the file again (#42).
        services.AddSingleton<ModelFolderChanges>();
        // The same for the gallery folder section; the Gallery's list listens too (#73, #74).
        services.AddSingleton<GalleryFolderChanges>();
        services.AddSingleton<ILoraCardList, LoraCardList>();

        // The datasets: the folders themselves are the data (#36). One editor, because the changes of one dataset wait for
        // each other in it.
        services.AddSingleton<DatasetReader>();
        services.AddSingleton<DatasetEditor>();
        services.AddSingleton(sp => new DatasetImport(
            sp.GetRequiredService<DatasetEditor>(), StudioPaths.DatasetImportFolder, sp.GetRequiredService<ILogger<DatasetImport>>()));
        services.AddSingleton<IPngMaker, SkiaPngMaker>();
        services.AddSingleton<DatasetExport>();

        // The check before a training (#139): one run in the whole app, which goes on whatever page is open.
        services.AddSingleton<Datasets.Checking.IDatasetChecks, Datasets.Checking.DatasetChecks>();
        services.AddSingleton(sp => new Datasets.Checking.TaggerScores(
            StudioPaths.CheckCacheFolder, TaggerModel.Revision, sp.GetRequiredService<ILogger<Datasets.Checking.TaggerScores>>()));

        // A training in the user's own AI-Toolkit (#147). Resolving it asks nobody.
        services.AddSingleton<Core.Training.IAiToolkit>(_ => new Core.Training.AiToolkitClient(Core.Training.AiToolkitClient.NewHttp()));
        services.AddSingleton<Training.ITrainings, Training.Trainings>();
        services.AddSingleton<Training.ITrainingWatch, Training.TrainingWatch>();
        services.AddSingleton<Training.TrainedLoras>();

        // The AI programs the user has registered (#166). Resolving them asks nobody and starts nothing.
        services.AddSingleton<Installs.IStartedPrograms, Installs.WindowsStartedPrograms>();
        services.AddSingleton<Installs.ILocalPages, Installs.LocalPages>();
        services.AddSingleton<Installs.IInstallationUpdater, Installs.InstallationUpdater>();
        services.AddSingleton<Installs.IInstallations>(sp => new Installs.Installations(
            sp.GetRequiredService<IStudioSettingsStore>(), sp.GetRequiredService<Installs.IStartedPrograms>(), sp.GetRequiredService<Installs.ILocalPages>(),
            sp.GetRequiredService<Core.Training.IAiToolkit>(), sp.GetRequiredService<Installs.IInstallationUpdater>(),
            sp.GetRequiredService<DiffusionNexus.Studio.Engine.Programs.IProgramInstaller>(), new Core.Installations.PendingInstalls(StudioPaths.PendingInstallsFolder, sp.GetRequiredService<ILogger<Core.Installations.PendingInstalls>>()),
            sp.GetRequiredService<GalleryFolderChanges>(), sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<LogSecrets>(), StudioPaths.ProgramOutputFolder, logger: sp.GetRequiredService<ILogger<Installs.Installations>>()));
        services.AddSingleton<Installs.IOldInstallations>(sp => new Installs.OldInstallations(
            sp.GetRequiredService<IStudioSettingsStore>(), () => sp.GetRequiredService<Data.Legacy.ILegacyImportService>().ResolveSourcePathAsync(),
            path => Data.Legacy.LegacyInstallations.ReadAsync(path, CancellationToken.None), StudioPaths.HasOwnDataFolder,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), sp.GetRequiredService<ILogger<Installs.OldInstallations>>()));

        // Whether Studio may close while something is being installed (#191). Resolving it starts nothing; Program.cs gives it the window.
        services.AddSingleton(sp => new Closing.StudioClosing(
            sp.GetRequiredService<Installs.IInstallations>(), sp.GetRequiredService<DiffusionNexus.Studio.Engine.IEngine>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<Closing.StudioClosing>>()));

        // The engine asks for small copies of the pictures it describes (#117); the library that can make them is here.
        services.AddSingleton<DiffusionNexus.Studio.Engine.Captions.IEnginePictures, Engine.EnginePictures>();
        services.AddSingleton<IDatasetList, DatasetList>();
        services.AddSingleton<DatasetMediaKeys>();
        services.AddSingleton(sp => new DatasetPreviews(
            StudioPaths.DatasetPreviewFolder, sp.GetRequiredService<ILogger<DatasetPreviews>>(),
            new WindowsVideoPictures(sp.GetRequiredService<ILogger<WindowsVideoPictures>>())));

        // The gallery's files (#74): the folders themselves are the data, read into memory at the first visit of the page. Their
        // pictures go through the datasets' three media parts above, which only know "a file".
        services.AddSingleton<IGalleryList, GalleryList>();

        // The tags of the checked pictures (#83), in memory for the filter by tags. Resolving it reads nothing: the first window that needs it does.
        services.AddSingleton<IGalleryTagIndex, GalleryTagIndex>();

        // Which rated pictures are still (#101). Made by the first window that opens the Gallery, and from then on it follows the files and the ratings.
        services.AddSingleton<IStillLook, StillLook>();

        // "Check my pictures" (#82): one run for the whole app, and Studio's own tagger behind it. Resolving them loads and fetches nothing.
        services.AddSingleton<IPictureTagger, OnnxPictureTagger>();
        services.AddSingleton<ITaggerFiles, TaggerFiles>();
        services.AddSingleton<IPictureChecks, PictureChecks>();

        // The Civitai and Hugging Face keys (#42): DPAPI in the old app's format. The check has its own HttpClient with a
        // 15 s timeout until the downloads (#43) bring the shared gateway. Studio runs on Windows only; the check is for the
        // platform analyzer, which DPAPI needs.
        services.AddSingleton<IKeyProtector>(_ => OperatingSystem.IsWindows()
            ? new DpapiKeyProtector()
            : throw new PlatformNotSupportedException("The keys are protected with Windows DPAPI."));
        services.AddSingleton<IApiKeys, ApiKeys>();
        services.AddSingleton<IFolderReachability, FolderReachability>();

        // The install history Studio and the installer share (#25). Resolving it reads nothing and makes no folder.
        services.AddDiffusionNexusInstallHistory(options =>
        {
            if (StudioPaths.TestInstallHistoryFolder is { } folder) options.Folder = folder;
        });

        // Studio writes into it too (#131): under this name, and its open pages hear of it.
        services.AddSingleton(new InstallRunApp("DiffusionNexus Studio", AppVersion.Display));
        services.AddSingleton<OwnInstallRuns>();
        services.AddSingleton<IInstallHistory>(sp => new ToldInstallHistory(
            new FileInstallHistory(sp.GetRequiredService<InstallHistoryOptions>()), sp.GetRequiredService<OwnInstallRuns>(), sp.GetRequiredService<ILogger<ToldInstallHistory>>()));
        services.AddSingleton<IApiKeyCheck>(sp => new ApiKeyCheck(
            new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, sp.GetRequiredService<LogSecrets>()));

        // The search. Every ISearchSource registered anywhere feeds it.
        services.AddSingleton<ISearchSource, PageSearchSource>();
        services.AddSingleton<ISearchSource, DatasetSearchSource>();
        services.AddSingleton<ISearchSource, LoraSearchSource>();
        services.AddSingleton<ISearchSource, Downloads.CivitaiLinkSearchSource>();
        services.AddSingleton<ISearchSource, Downloads.HuggingFaceLinkSearchSource>();
        services.AddSingleton<ISearchSource, Downloads.CivitaiSearchSource>();
        services.AddSingleton<ISearchSource, GallerySearchSource>();
        services.AddSingleton<SearchIndex>();

        // Scoped: one per window.
        services.AddScoped<PageSearch>();
        services.AddScoped<WindowFocus>();

        // Which download dialog is open in the window (#43).
        services.AddScoped<Downloads.DownloadPrompt>();
        services.AddScoped<Downloads.DownloadsPanelState>();

        // Whether the console's drawer is open in the window, and at which levels (#99).
        services.AddScoped<Console.ConsolePanelState>();
        services.AddScoped<Installs.ProgramEnding>();

        // Browse Civitai (#44): this window's filter, results and place, so coming back asks Civitai nothing. The base
        // models Civitai knows are read when the page first opens (the civitai repository, a week's cache in Studio's own
        // folder), never at app start.
        services.AddScoped<Downloads.BrowseSession>();

        // The Recipes page (#49): this window's view, search, selection and place, and the cards' small pictures (made the
        // way the dataset tiles get theirs, in a cache folder of their own).
        services.AddScoped<Recipes.RecipesSession>();
        services.AddSingleton(sp => new Recipes.RecipePreviews(
            sp.GetRequiredService<DiffusionNexus.Studio.Downloads.Recipes.IRecipes>(), StudioPaths.RecipePreviewFolder,
            sp.GetRequiredService<ILogger<Recipes.RecipePreviews>>()));

        // The Gallery (#74): this window's layout, toolbar, selection and items. The files are the one list's.
        services.AddScoped<GallerySession>();

        // The Image Comparer (#113): what is open in this window, and what is on its stage.
        services.AddScoped<Comparing.ComparerSession>();
        services.AddScoped<NewSetErrand>();

        services.AddSingleton<DiffusionNexus.Studio.Civitai.ICivitaiBaseModelCatalog>(_ =>
            new DiffusionNexus.Studio.Civitai.CivitaiBaseModelCatalog(httpClient: null, cacheDirectory: StudioPaths.CivitaiCacheFolder));

        // The LoRA cards whose file arrived in this session ("New"), in memory.
        services.AddSingleton<Downloads.NewLoraMarks>();

        // Open image viewers, found by id from an undocked viewer window.
        services.AddSingleton<ViewerSessions>();
        services.AddScoped<DockedViewerHost>();
        services.AddSingleton<IViewerWindowHost>(sp => ElectronDetection.IsActive
            ? new ElectronViewerWindowHost(sp.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>())
            : new NullViewerWindowHost());
        services.AddSingleton<IClipboard>(_ => ElectronDetection.IsActive ? new ElectronClipboard() : new NullClipboard());

        // Dragging files out of the Gallery into another program (#81): Electron's own drag, and the picture beside the mouse.
        services.AddSingleton<IFileDrag>(sp => ElectronDetection.IsActive
            ? new ElectronFileDrag(sp.GetRequiredService<ILogger<ElectronFileDrag>>())
            : new NullFileDrag());
        services.AddSingleton(sp => new DragPicture(sp.GetRequiredService<DatasetPreviews>(), sp.GetRequiredService<TimeProvider>()));

        // Show in Explorer, open on Civitai, pick the old database: Electron's, or nothing outside it.
        services.AddSingleton<IDesktopShell>(sp => ElectronDetection.IsActive
            ? new ElectronDesktopShell(sp.GetRequiredService<ILogger<ElectronDesktopShell>>())
            : new NullDesktopShell());

        // How Studio deletes the user's files: to the Recycle Bin or not at all.
        services.AddSingleton<IRecycleBin>(sp => ElectronDetection.IsActive
            ? new ElectronRecycleBin(sp.GetRequiredService<ILogger<ElectronRecycleBin>>())
            : new NullRecycleBin());

        // EF Core writes every SQL command to the log at Information, and one import of a real library runs
        // tens of thousands of them (279,000 log lines in the check of 2026-12-11). Nobody reads that stream
        // in an installed app, and writing it costs time: the library's warnings and errors only.
        services.AddLogging(logging => logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning));

        // A grid of ~1,800 lazy pictures asks the picture endpoint once per picture and the web server logs about five
        // lines per request, so its warnings and errors only (Microsoft.Hosting.Lifetime's "Now listening on" is not
        // under this category and stays).
        services.AddLogging(logging => logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning));

        // The Unified Console (#99): every ILogger of the app writes into it, Studio's own and the framework's. What it takes is its own
        // rule. Studio's own lines go nowhere else: .NET's default listeners print on the caller's thread, one of them into Windows'
        // event log.
        services.AddLogging(logging =>
        {
            logging.Services.AddSingleton<ILoggerProvider, StudioLogProvider>();
            logging.AddFilter<StudioLogProvider>(StudioLogProvider.Takes);
            logging.AddFilter("DiffusionNexus", LogLevel.None);
        });
        services.AddSingleton<Console.UncaughtErrors>();
        services.AddSingleton<Console.SdkLog>();

        return services;
    }
}
