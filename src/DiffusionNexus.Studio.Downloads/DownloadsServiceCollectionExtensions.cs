using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Civitai;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>The download system's half of the container: one queue for the whole app.</summary>
public static class DownloadsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the queue as <see cref="IDownloads"/>. It needs <see cref="IStudioSettingsStore"/> (AddStudioCore) and
    /// <see cref="IApiKeys"/> (the host). The handlers are every <see cref="IDownloadKindHandler"/> registered.
    /// </summary>
    public static IServiceCollection AddStudioDownloads(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // What arrives as a LoRA goes into the library; the offers turn a Civitai link into requests. Both need
        // ILoraLibrary and IStudioDatabase (AddStudioData) and ICivitaiClient (AddStudioCivitai).
        services.AddSingleton<IDownloadKindHandler, LoraDownloadHandler>();
        services.AddSingleton<ICivitaiOffers, CivitaiOffers>();
        services.AddSingleton<IFreeSpace, DriveFreeSpace>();

        // Until the Installer SDK 2.8.0 package is published, no transfer is possible: NoTransport fails every fetch with a
        // sentence. The SDK transport takes its place in #43's last step.
        services.AddSingleton<IFileTransport, NoTransport>();

        // Built by hand: its constructor names the internal transport seam. Resolving it reads nothing; StartAsync does.
        services.AddSingleton<IDownloads>(sp => new DownloadQueue(
            sp.GetRequiredService<IFileTransport>(),
            sp.GetRequiredService<IStudioSettingsStore>(),
            sp.GetRequiredService<IApiKeys>(),
            sp.GetServices<IDownloadKindHandler>(),
            new DownloadsOptions(StudioPaths.DownloadsFile)));

        return services;
    }
}
