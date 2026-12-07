using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Core;

/// <summary>The framework-free half of the container.</summary>
public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddStudioCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
