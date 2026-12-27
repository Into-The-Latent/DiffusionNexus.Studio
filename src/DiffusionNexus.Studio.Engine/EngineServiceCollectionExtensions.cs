using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine;

/// <summary>The engine's half of the container (#117): one engine for the whole app.</summary>
public static class EngineServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IEngine"/>. It needs <see cref="IStudioSettingsStore"/> (AddStudioCore) and the download queue (AddStudioDownloads). Resolving
    /// it does nothing; <c>Program.cs</c> starts it.
    /// </summary>
    public static IServiceCollection AddStudioEngine(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ChildProcesses>();
        services.AddSingleton<ProgramRunner>();
        services.AddSingleton<IGraphicsCards>(sp => new GraphicsCards(sp.GetRequiredService<ProgramRunner>()));
        services.AddSingleton<IEngineSdk, EngineSdk>();
        services.AddSingleton<ICaptionModel, CaptionModel>();
        services.AddSingleton<IEngineProcess, EngineProcess>();
        services.AddSingleton<EngineCheck>();
        services.AddSingleton<EngineRemoval>();

        // By hand: both are told which folder the engine finds its pictures in.
        services.AddSingleton(sp => new EngineInstaller(
            sp.GetRequiredService<IEngineSdk>(), sp.GetRequiredService<IEngineProcess>(), sp.GetRequiredService<ICaptionModel>(), sp.GetRequiredService<EngineCheck>(),
            StudioPaths.EngineInputFolder, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<EngineInstaller>>()));
        services.AddSingleton<IEngine>(sp => new EngineHost(
            sp.GetRequiredService<EngineCheck>(), sp.GetRequiredService<EngineInstaller>(), sp.GetRequiredService<EngineRemoval>(),
            sp.GetRequiredService<IEngineProcess>(), sp.GetRequiredService<IStudioSettingsStore>(), StudioPaths.EngineInputFolder,
            sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<EngineHost>>()));
        return services;
    }
}
