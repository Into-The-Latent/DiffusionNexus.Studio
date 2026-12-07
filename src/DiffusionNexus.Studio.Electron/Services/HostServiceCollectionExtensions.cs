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
        return services;
    }
}
