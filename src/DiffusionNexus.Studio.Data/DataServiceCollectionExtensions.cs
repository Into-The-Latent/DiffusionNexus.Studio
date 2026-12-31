using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Data;

/// <summary>The library's half of the container: Studio's own database and the services on it.</summary>
public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddStudioData(this IServiceCollection services, StudioDataOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(options);

        // A factory, never a context: every operation makes its own context and disposes it before it returns.
        services.AddDbContextFactory<StudioDbContext>(o => o.UseSqlite(StudioDatabase.ConnectionString(options.DatabaseFile)));
        services.AddSingleton<IStudioDatabase, StudioDatabase>();

        // Shared by the marks, which say that they wait, and the import, which lets them go first.
        services.AddSingleton<UserWrites>();

        // One import state for the whole app. Built by hand: its constructor names the internal context factory.
        // IStudioSettingsStore comes from AddStudioCore.
        services.AddSingleton<ILegacyImportService>(sp => new LegacyImportService(
            sp.GetRequiredService<IDbContextFactory<StudioDbContext>>(),
            options,
            sp.GetRequiredService<IStudioSettingsStore>(),
            sp.GetRequiredService<IStudioDatabase>(),
            galleryChanged: sp.GetRequiredService<GalleryMarks>().RaiseChanged,
            userWrites: sp.GetRequiredService<UserWrites>(),
            logger: sp.GetService<ILogger<LegacyImportService>>()));

        // Stateless: every query makes its own context. Built by hand for the same reason as the import service.
        services.AddSingleton<ILoraLibrary>(sp => new LoraLibrary(
            sp.GetRequiredService<IDbContextFactory<StudioDbContext>>(),
            options,
            sp.GetRequiredService<IStudioSettingsStore>(),
            sp.GetRequiredService<IStudioDatabase>(),
            userWrites: sp.GetRequiredService<UserWrites>()));

        // The gallery's ratings and marks (#75). One instance under both types: the import raises its event.
        services.AddSingleton(sp => new GalleryMarks(
            sp.GetRequiredService<IDbContextFactory<StudioDbContext>>(), sp.GetRequiredService<IStudioDatabase>(), sp.GetRequiredService<UserWrites>()));
        services.AddSingleton<IGalleryMarks>(sp => sp.GetRequiredService<GalleryMarks>());

        return services;
    }
}
