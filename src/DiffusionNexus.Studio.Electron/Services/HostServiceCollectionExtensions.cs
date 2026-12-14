using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;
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
            sp.GetRequiredService<IAppReleaseFeed>()));

        // The one list of LoRA cards: the LoRA Viewer and the search read it.
        services.AddSingleton<ILoraCardList, LoraCardList>();

        // The search. Every ISearchSource registered anywhere feeds it; the pages' and the LoRAs' sources
        // are here, the datasets' comes with whatever provides datasets.
        services.AddSingleton<ISearchSource, PageSearchSource>();
        services.AddSingleton<ISearchSource, LoraSearchSource>();
        services.AddSingleton<SearchIndex>();

        // Scoped: one per window.
        services.AddScoped<PageSearch>();

        // Open image viewers, found by id from an undocked viewer window.
        services.AddSingleton<ViewerSessions>();
        services.AddScoped<DockedViewerHost>();
        services.AddSingleton<IViewerWindowHost>(sp => ElectronDetection.IsActive
            ? new ElectronViewerWindowHost(sp.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>())
            : new NullViewerWindowHost());
        services.AddSingleton<IClipboard>(_ => ElectronDetection.IsActive ? new ElectronClipboard() : new NullClipboard());

        // Show in Explorer, open on Civitai, pick the old database: Electron's, or nothing outside it.
        services.AddSingleton<IDesktopShell>(_ => ElectronDetection.IsActive ? new ElectronDesktopShell() : new NullDesktopShell());

        // How Studio deletes the user's files: to the Recycle Bin or not at all.
        services.AddSingleton<IRecycleBin>(_ => ElectronDetection.IsActive ? new ElectronRecycleBin() : new NullRecycleBin());

        // EF Core writes every SQL command to the log at Information, and one import of a real library runs
        // tens of thousands of them (279,000 log lines in the check of 2026-12-11). Nobody reads that stream
        // in an installed app, and writing it costs time: the library's warnings and errors only.
        services.AddLogging(logging => logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning));

        // A grid of ~1,800 lazy pictures asks the picture endpoint once per picture and the web server logs about five
        // lines per request, so its warnings and errors only (Microsoft.Hosting.Lifetime's "Now listening on" is not
        // under this category and stays).
        services.AddLogging(logging => logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning));

        return services;
    }
}
