using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Core;

/// <summary>The framework-free half of the container.</summary>
public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddStudioCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IStudioSettingsStore>(sp => new JsonStudioSettingsStore(
            StudioPaths.SettingsFile, sp.GetService<ILogger<JsonStudioSettingsStore>>()));
        services.AddSingleton<IUpdateChannelService>(sp => new UpdateChannelService(
            sp.GetRequiredService<IStudioSettingsStore>(),
            () => Environment.GetEnvironmentVariable(UpdateChannelService.EnvironmentVariable)));
        services.AddSingleton<IShellSettings, ShellSettings>();
        services.AddSingleton<IContentModeService, ContentModeService>();

        // The Unified Console (#99): its lines, what must never be in one, and the file. The host feeds it (AddStudioHostServices) and
        // starts the file (Program.cs): resolving any of them writes nothing and makes no folder.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<StudioLog>();
        services.AddSingleton<LogSecrets>();
        services.AddSingleton(sp => new LogFile(
            sp.GetRequiredService<StudioLog>(), sp.GetRequiredService<LogSecrets>(), StudioPaths.LogsFolder, sp.GetRequiredService<TimeProvider>()));

        return services;
    }
}
