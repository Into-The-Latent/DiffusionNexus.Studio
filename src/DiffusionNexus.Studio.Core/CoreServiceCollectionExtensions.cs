using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Core;

/// <summary>The framework-free half of the container.</summary>
public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddStudioCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IStudioSettingsStore>(_ => new JsonStudioSettingsStore(StudioPaths.SettingsFile));
        services.AddSingleton<IUpdateChannelService>(sp => new UpdateChannelService(
            sp.GetRequiredService<IStudioSettingsStore>(),
            () => Environment.GetEnvironmentVariable(UpdateChannelService.EnvironmentVariable)));
        services.AddSingleton<IShellSettings, ShellSettings>();
        services.AddSingleton<IContentModeService, ContentModeService>();

        return services;
    }
}
