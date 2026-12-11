using DiffusionNexus.Studio.Data.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

        return services;
    }
}
