using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Mockups;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Closing;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Library;
using DiffusionNexus.Studio.Electron.Services.Recipes;
using DiffusionNexus.Studio.Electron.Updates;
using DiffusionNexus.Studio.Engine;
using ElectronNET.API;
using ElectronNET.API.Entities;

// NOTE: DiffusionNexus.Studio.Electron.Components is deliberately NOT imported: its `App`
// component collides with ElectronNET.API.App. The Blazor root is fully qualified below instead.
using BlazorApp = DiffusionNexus.Studio.Electron.Components.App;

var builder = WebApplication.CreateBuilder(args);

// Static web assets -- app.css, the scoped-CSS bundle, and blazor.web.js itself -- live in the
// build manifest, not physically under wwwroot. ASP.NET loads that manifest automatically ONLY in
// the Development environment, and this project sets NoDefaultLaunchSettingsFile, so there is no
// launchSettings.json to set ASPNETCORE_ENVIRONMENT and the app always starts in Production.
// Without this call every static asset 404s when running from build output: the UI renders
// unstyled AND blazor.web.js never loads, so not a single button works. Safe to call
// unconditionally -- it is a no-op when the manifest is absent, which is the published case.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddElectron();

builder.Services.AddStudioCore();
builder.Services.AddStudioData(new StudioDataOptions(StudioPaths.DatabaseFile, StudioPaths.ThumbnailFolder));

// The one door to Civitai's API: one pacer, one cooldown and one cache behind both lanes.
builder.Services.AddStudioCivitai();

// The one way in for downloads: one queue for the whole app (#43).
builder.Services.AddStudioDownloads();

// Studio's own ComfyUI (#117): one engine for the whole app.
builder.Services.AddStudioEngine();

// The host-owned services. In an extension method rather than loose statements here, because
// nothing in this file is reachable from a test: it is top-level statements in an executable with
// its own generated Main. DependencyInjectionTests covers exactly what the app runs.
builder.Services.AddStudioHostServices();

// MOCKUP (slice 2): sample data behind the module pages that are not built yet. Taking the mockups
// out is deleting this line and the two Mockups folders.
builder.Services.AddStudioMockups();

// The Electron shell is only spun up when the app is launched through Electron; running the
// project directly still serves the Blazor UI in a browser, which keeps plain `dotnet run`
// useful for UI work without paying Electron startup on every iteration.
builder.UseElectron(args, async (IServiceProvider services) =>
{
    // The window is created visible (see MainWindowOptions): the start-up screen closes the moment it
    // exists, so it must be on screen from then on.
    var window = await Electron.WindowManager.CreateWindowAsync(MainWindowOptions.Create());

    // The main window is the app: closing it quits, undocked viewer windows included. Without this an
    // open viewer window keeps Electron (and this process) alive until Blazor drops the main window's
    // circuit, which can take minutes when the disconnect message is lost.
    window.OnClosed += () => Electron.App.Quit();

    // Every way to close it comes here, also the ones that were not held. Electron's side holds only what it was told to (#191).
    var closing = services.GetRequiredService<StudioClosing>();
    window.OnClose += closing.Pressed;
    closing.Watch(new ElectronWindowDoor(window.Id));

    // Wired once, here, rather than from a component -- see UpdaterLog for why.
    var log = services.GetRequiredService<UpdaterLog>();

    Electron.AutoUpdater.OnCheckingForUpdate += log.MarkChecking;
    Electron.AutoUpdater.OnUpdateNotAvailable += _ => log.MarkUpToDate();
    Electron.AutoUpdater.OnUpdateAvailable += info => log.MarkAvailable(info.Version);
    Electron.AutoUpdater.OnDownloadProgress += p => log.MarkProgress(p.Percent);
    Electron.AutoUpdater.OnError += error => log.MarkFailed(error);
    Electron.AutoUpdater.OnUpdateDownloaded += info => log.MarkUpdateReady(info.Version);

    // Check once at startup, fire-and-forget so a slow or unreachable GitHub cannot delay the
    // window. Through AppUpdateChecker, never the updater directly: it puts the check on the
    // Stable or Preview channel, turns install-on-close off, and never throws.
    var appUpdates = services.GetRequiredService<AppUpdateChecker>();
    _ = Task.Run(() => StartUp.RunAsync(services, "Looking for an update of Studio", appUpdates.CheckAsync));
});

// The server listens on loopback only; host filtering also turns away a page whose domain was rebound to 127.0.0.1.
// Only the names Studio's windows load (LocalHosts says which and why).
builder.AnswerOnlyLocalHosts();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<BlazorApp>()
    .AddInteractiveServerRenderMode();

// The library's pictures, by ID only (/library/images/{id}?size=thumb|full).
LibraryImageEndpoint.Map(app);

// The datasets' pictures and videos, by a key Studio gave out only (/datasets-media/{key}?size=thumb|full).
DatasetMediaEndpoint.Map(app);

// A saved recipe's picture, by the picture's id only (/recipes/pictures/{id}, #48), or its card's small one (?size=thumb, #49).
RecipePictureEndpoint.Map(app);

// The Unified Console (#99): from here on the log is kept in a file too, before anything below can go wrong. The only place that starts it.
StartUp.BeginLog(app.Services, Path.GetDirectoryName(StudioPaths.SettingsFile)!, args);

// Read the remembered settings before anything renders. The prerender would otherwise draw the
// first page with the defaults (SFW, sidebar open) while the file is still being read, and flip after
// the circuit connects. Neither load throws for a bad file.
await app.Services.GetRequiredService<IShellSettings>().LoadAsync();
await app.Services.GetRequiredService<IContentModeService>().LoadAsync();

// Create or migrate the library in the background (backup first, restored on failure): the window never waits for it.
// The library pages say "Opening your library…" until it is ready, and why when it cannot be opened.
_ = LibraryStartup.StartOpening(
    app.Services.GetRequiredService<IStudioDatabase>(), app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LibraryStartup)));

// The list of downloads: read in the background, and what was running goes on by itself (#43). Nothing waits for it.
_ = StartUp.RunAsync(app.Services, "Reading the list of downloads", () => app.Services.GetRequiredService<IDownloads>().StartAsync());

// The waitlist (#47): read in the background, and the old app's list brought over once. It asks Civitai nothing and
// downloads nothing by itself.
_ = StartUp.RunAsync(app.Services, "Reading the waitlist",
    () => app.Services.GetRequiredService<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>().StartAsync());

// The recipes (#49): the old app's recipes are brought over once, in the background; its folder is only read. It asks
// Civitai nothing and never throws.
_ = StartUp.RunAsync(app.Services, "Bringing over the old app's recipes",
    () => app.Services.GetRequiredService<DiffusionNexus.Studio.Downloads.Recipes.IRecipes>().StartAsync());

// The LoRA Viewer's pictures (#51): the ones without a copy on this PC are fetched in the background, paced like every
// call to Civitai. It only subscribes here; the first pass begins when the library is open.
_ = StartUp.RunAsync(app.Services, "Starting to keep the LoRA Viewer's pictures",
    () => { app.Services.GetRequiredService<ILoraPreviewCopies>().Start(); return Task.CompletedTask; });

// The engine (#117): only a look whether there is one; it is started when something needs it. An installation that was fetching its model goes on.
_ = StartUp.RunAsync(app.Services, "Looking at the engine", () => app.Services.GetRequiredService<IEngine>().StartAsync());

// It ends with Studio. Nobody can wait here; Windows ends whatever is left of it with this process (ChildProcesses).
app.Lifetime.ApplicationStopping.Register(() => _ = app.Services.GetRequiredService<IEngine>().EndAsync());

// The same for a program that is being installed (#190): it can be tried again next time.
app.Lifetime.ApplicationStopping.Register(() => _ = app.Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Installs.IInstallations>().EndInstallingAsync());

// Previews of pictures nobody looked at for months. In the background, and it never throws.
_ = StartUp.RunAsync(app.Services, "Tidying the datasets' previews", () => app.Services.GetRequiredService<DatasetPreviews>().SweepAsync());
_ = StartUp.RunAsync(app.Services, "Tidying what the tagger saw", () => app.Services.GetRequiredService<TaggerScores>().SweepAsync());
_ = StartUp.RunAsync(app.Services, "Tidying the recipes' previews", () => app.Services.GetRequiredService<RecipePreviews>().SweepAsync());

app.Run();
