using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.HuggingFace;
using DiffusionNexus.Studio.Downloads.Models;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Downloads.Waitlist;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>The download system's half of the container: one queue and one waitlist for the whole app.</summary>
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

        // The pictures the LoRA Viewer's cards show, kept on this PC (#51). Resolving it does nothing; Program.cs starts it.
        services.AddSingleton<ILoraPreviewCopies>(sp => new LoraPreviewCopies(
            sp.GetRequiredService<DiffusionNexus.Studio.Data.Library.ILoraLibrary>(),
            sp.GetRequiredService<DiffusionNexus.Studio.Data.Store.IStudioDatabase>(),
            sp.GetRequiredService<LoraFolderChanges>(),
            sp.GetRequiredService<DiffusionNexus.Studio.Civitai.ICivitaiPreviewPictures>(),
            sp.GetService<ILogger<LoraPreviewCopies>>()));

        // A model's file (#46) needs nothing once it has arrived: no library entry. One handler per model kind.
        foreach (var kind in ModelKinds.All)
            services.AddSingleton<IDownloadKindHandler>(new ModelFileHandler(kind));

        // Nor does a file of Studio's own tools (#82): the tool looks for it when it needs it.
        services.AddSingleton<IDownloadKindHandler, StudioToolHandler>();

        // A pasted Hugging Face file link (#46): one HEAD per dialog, on a client of its own that never follows a redirect
        // (the key goes to huggingface.co only) and gives up after 15 s, as the key check does.
        services.AddSingleton<IHuggingFaceOffers>(sp => new HuggingFaceOffers(
            new HttpClient(HuggingFaceOffers.NewHandler()) { Timeout = TimeSpan.FromSeconds(15) },
            sp.GetRequiredService<IApiKeys>(),
            sp.GetRequiredService<IStudioSettingsStore>()));

        services.AddSingleton<IFreeSpace, DriveFreeSpace>();

        // The transfer: the Installer SDK's resumable download, with one HttpClient of its own and no overall timeout.
        services.AddSingleton<IFileTransport, SdkFileTransport>();

        // Built by hand: its constructor names the internal transport seam. Resolving it reads nothing; StartAsync does.
        services.AddSingleton<IDownloads>(sp =>
        {
            var queue = new DownloadQueue(
                sp.GetRequiredService<IFileTransport>(),
                sp.GetRequiredService<IStudioSettingsStore>(),
                sp.GetRequiredService<IApiKeys>(),
                sp.GetServices<IDownloadKindHandler>(),
                new DownloadsOptions(StudioPaths.DownloadsFile),
                sp.GetService<ILogger<DownloadQueue>>());

            // A LoRA that arrived while Studio's library could not take it goes in as soon as the library is open, in the
            // same session. Both singletons: never unsubscribed.
            var database = sp.GetRequiredService<DiffusionNexus.Studio.Data.Store.IStudioDatabase>();
            database.Changed += () =>
            {
                if (database.Status == DiffusionNexus.Studio.Data.Store.DatabaseStatus.Ready)
                    _ = queue.RetryOpenArrivalsAsync();
            };
            return queue;
        });

        // The clock the waitlist and its rows read "now" from (#47); tests put their own in.
        services.TryAddSingleton(TimeProvider.System);

        // The waitlist for early-access LoRAs (#47): one for the whole app, beside the queue. Built by hand: its options are
        // internal. Resolving it reads nothing; StartAsync does. The old app's list is the one beside the old database the
        // library import would read (the setting, else the default), so a test run whose settings name a scratch database
        // never reads the owner's list. It is read once, and only read.
        services.AddSingleton<IWaitlist>(sp => new CivitaiWaitlist(
            sp.GetRequiredService<DiffusionNexus.Studio.Civitai.ICivitaiClient>(),
            sp.GetRequiredService<DiffusionNexus.Studio.Civitai.ICivitaiApiCache>(),
            sp.GetRequiredService<ICivitaiOffers>(),
            sp.GetRequiredService<IDownloads>(),
            sp.GetRequiredService<IApiKeys>(),
            new WaitlistOptions(StudioPaths.WaitlistFile)
            {
                Clock = sp.GetRequiredService<TimeProvider>(),
                OldAppFile = async ct => CivitaiWaitlist.OldAppFile(
                    await sp.GetRequiredService<DiffusionNexus.Studio.Data.Legacy.ILegacyImportService>().ResolveSourcePathAsync(ct).ConfigureAwait(false),
                    StudioPaths.HasOwnDataFolder,
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            },
            sp.GetService<ILogger<CivitaiWaitlist>>()));

        // The recipes of Civitai pictures (#48): one service for the whole app, so one load per picture at a time. Built by
        // hand: its constructor is internal. The store's root is also where a load caches the picture before it is saved.
        // Resolving it only clears day-old staging folders; nothing is asked of Civitai until a recipe is opened. StartAsync
        // brings the old app's recipes over once (#49), from the old app's folder by the waitlist's rule (OldAppFolder): a
        // test run with its own data folder never reads the owner's. They are only read.
        services.AddSingleton<IRecipes>(sp => new Recipes.Recipes(
            new CivitaiImageRecipeService(
                sp.GetRequiredService<DiffusionNexus.Studio.Civitai.ICivitaiClient>(),
                sp.GetRequiredService<DiffusionNexus.Studio.Civitai.ICivitaiSiteClient>(),
                sp.GetRequiredService<IApiKeys>(),
                StudioPaths.RecipesFolder),
            new RecipeStore(StudioPaths.RecipesFolder),
            sp.GetRequiredService<TimeProvider>(),
            async ct => OldAppRecipes.OldRoot(
                await sp.GetRequiredService<DiffusionNexus.Studio.Data.Legacy.ILegacyImportService>().ResolveSourcePathAsync(ct).ConfigureAwait(false),
                StudioPaths.HasOwnDataFolder,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            sp.GetService<ILogger<Recipes.Recipes>>()));

        return services;
    }
}
