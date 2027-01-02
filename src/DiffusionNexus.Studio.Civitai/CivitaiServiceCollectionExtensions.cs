using DiffusionNexus.Studio.Civitai.Training;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Civitai;

/// <summary>
/// Registers the one door to the Civitai API. Pulled out of <c>App.axaml.cs</c> so the sharing
/// invariant it exists to establish — one pacer, one cooldown, one cache behind both lanes — is
/// something a test can build a <see cref="ServiceProvider"/> from and assert directly, rather
/// than something only visible by reading the DI block in the app's startup file.
/// </summary>
/// <remarks>
/// In the old app this lived in the UI project, because its Civitai project carried no packages.
/// Studio's Civitai project references <c>Microsoft.Extensions.DependencyInjection.Abstractions</c>
/// like Core does, so the registration sits beside the types it registers.
/// </remarks>
public static class CivitaiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared pacer, cooldown and cache, the raw <see cref="CivitaiClient"/> (wired
    /// to report every 429 to the shared cooldown), and both gateway lanes: the default
    /// <see cref="ICivitaiClient"/> (interactive — a user is waiting) and the keyed
    /// <c>"background"</c> <see cref="ICivitaiClient"/> (nobody is waiting — library sync, the
    /// visible-tile update sweep).
    /// </summary>
    /// <remarks>
    /// Everything here is a singleton because the pacing timestamp, the 429 cooldown and the cache
    /// are the process's single opinion about Civitai — a second copy of any of them would pace,
    /// cool down and cache nothing. Both lanes resolve the same three collaborators through
    /// <c>sp.GetRequiredService</c>; that shared resolution, not anything special about the
    /// gateway class itself, is what makes a 429 drawn in one lane pause the other.
    /// </remarks>
    public static IServiceCollection AddStudioCivitai(this IServiceCollection services)
    {
        services.AddSingleton<CivitaiRateLimitCooldown>();
        services.AddSingleton<CivitaiResponseCache>();
        services.AddSingleton<ICivitaiApiCache>(sp => sp.GetRequiredService<CivitaiResponseCache>());
        services.AddSingleton<ICivitaiRequestPacer>(_ => new CivitaiRequestPacer());

        // The raw client, told to report every 429 to the shared cooldown the moment it sees one.
        // This is the single busiest HttpClient in the app — every call from every lane funnels
        // through it — so, same as the five other process-lifetime clients fixed alongside it,
        // PooledConnectionLifetime keeps it from pinning a stale DNS answer for the app's whole run.
        services.AddSingleton(sp => new CivitaiClient(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }),
            disposeHttpClient: true,
            rateLimitObserver: sp.GetRequiredService<CivitaiRateLimitCooldown>()));

        // Default lane: a user is waiting. Resolved by the browser, the detail panel, the
        // dialogs, the download path, the waitlist, the sorter and the pipeline installer.
        services.AddSingleton<ICivitaiClient>(sp => new CivitaiApiGateway(
            sp.GetRequiredService<CivitaiClient>(),
            sp.GetRequiredService<ICivitaiRequestPacer>(),
            sp.GetRequiredService<CivitaiRateLimitCooldown>(),
            sp.GetRequiredService<CivitaiResponseCache>(),
            CivitaiCallLane.Interactive));

        // Background lane: nobody is waiting. Library sync and the visible-tile update sweep.
        services.AddKeyedSingleton<ICivitaiClient>("background", (sp, _) => new CivitaiApiGateway(
            sp.GetRequiredService<CivitaiClient>(),
            sp.GetRequiredService<ICivitaiRequestPacer>(),
            sp.GetRequiredService<CivitaiRateLimitCooldown>(),
            sp.GetRequiredService<CivitaiResponseCache>(),
            CivitaiCallLane.Background));

        // A picture's recipe (#48): Civitai's page data for it (with the key, never redirected) and the picture file (no
        // key; its own 2-minute limit per file, so the client has no overall timeout).
        services.AddSingleton<ICivitaiSiteClient>(_ => new CivitaiSiteClient(
            new HttpClient(CivitaiSiteClient.NewSiteHandler()),
            new HttpClient(CivitaiSiteClient.NewPictureHandler()) { Timeout = Timeout.InfiniteTimeSpan }));

        // The LoRA cards' pictures for this PC (#51): the same picture client, with a turn in the one pacer and behind the one cooldown.
        services.AddSingleton<ICivitaiPreviewPictures>(sp => new CivitaiPreviewPictures(
            sp.GetRequiredService<ICivitaiSiteClient>(),
            sp.GetRequiredService<ICivitaiRequestPacer>(),
            sp.GetRequiredService<CivitaiRateLimitCooldown>()));

        // What a training would cost (#182). A client of its own: nine prices would wait for each other in the pacer. An answer is a few KB.
        services.AddSingleton<ICivitaiToken, CivitaiKeyToken>();
        services.AddSingleton<ICivitaiTraining>(sp => new CivitaiTrainingClient(
            new HttpClient(CivitaiTrainingClient.NewHandler()) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 4 * 1024 * 1024 },
            sp.GetRequiredService<ICivitaiToken>()));

        return services;
    }
}
