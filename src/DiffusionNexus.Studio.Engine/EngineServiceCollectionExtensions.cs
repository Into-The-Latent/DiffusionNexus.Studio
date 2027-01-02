using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Programs;
using DiffusionNexus.Studio.Engine.Running;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine;

/// <summary>The engine's half of the container (#117): one engine for the whole app.</summary>
public static class EngineServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IEngine"/> and <see cref="ICaptionWriter"/>, and for the user's programs <see cref="IProgramCatalog"/> and <see cref="IProgramInstaller"/>. They need <see cref="IStudioSettingsStore"/> (AddStudioCore), the download queue
    /// (AddStudioDownloads), and from the host <see cref="DatasetEditor"/>, <see cref="IEnginePictures"/>, the install history (<see cref="IInstallHistory"/>)
    /// and what Studio is called in it (<see cref="InstallRunApp"/>). Resolving them does nothing;
    /// <c>Program.cs</c> starts the engine's.
    /// </summary>
    public static IServiceCollection AddStudioEngine(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ChildProcesses>();
        services.AddSingleton<ProgramRunner>();
        services.AddSingleton<IGraphicsCards>(sp => new GraphicsCards(sp.GetRequiredService<ProgramRunner>()));
        services.AddSingleton<EngineSdk>();
        services.AddSingleton<IEngineSdk>(sp => sp.GetRequiredService<EngineSdk>());
        services.AddSingleton<IProgramSdk>(sp => sp.GetRequiredService<EngineSdk>());
        services.AddSingleton<InstallTurn>();
        services.AddSingleton<ICaptionModel, CaptionModel>();
        services.AddSingleton<IEngineProcess, EngineProcess>();
        services.AddSingleton<EngineCheck>();
        services.AddSingleton<EngineRemoval>();

        services.AddSingleton(sp => new EngineHistory(
            sp.GetRequiredService<IInstallHistory>(), sp.GetRequiredService<InstallRunApp>(), sp.GetRequiredService<LogSecrets>(), sp.GetRequiredService<TimeProvider>()));

        // By hand: these are told which folder the engine finds its pictures in.
        services.AddSingleton(sp => new EngineInstaller(
            sp.GetRequiredService<IEngineSdk>(), sp.GetRequiredService<IEngineProcess>(), sp.GetRequiredService<ICaptionModel>(), sp.GetRequiredService<EngineCheck>(),
            sp.GetRequiredService<IGraphicsMemory>(), sp.GetRequiredService<EngineHistory>(), sp.GetRequiredService<InstallTurn>(), StudioPaths.EngineInputFolder, sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<EngineInstaller>>()));
        services.AddSingleton(sp => new ModelChanger(
            sp.GetRequiredService<IEngineSdk>(), sp.GetRequiredService<IEngineProcess>(), sp.GetRequiredService<ICaptionModel>(), sp.GetRequiredService<EngineCheck>(),
            sp.GetRequiredService<IGraphicsMemory>(), StudioPaths.EngineInputFolder, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<ModelChanger>>()));
        services.AddSingleton<IEngine>(sp => new EngineHost(
            sp.GetRequiredService<EngineCheck>(), sp.GetRequiredService<EngineInstaller>(), sp.GetRequiredService<EngineRemoval>(), sp.GetRequiredService<ModelChanger>(),
            sp.GetRequiredService<IEngineProcess>(), sp.GetRequiredService<IStudioSettingsStore>(), StudioPaths.EngineInputFolder,
            sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<EngineHost>>()));

        // The engine's own python is not a program the user could close.
        services.AddSingleton<IGraphicsMemory>(sp =>
            new GraphicsMemory(sp.GetRequiredService<ProgramRunner>(), isEngine: sp.GetRequiredService<ChildProcesses>().Holds));
        services.AddSingleton<ICaptionWriter>(sp => new CaptionWriter(
            sp.GetRequiredService<IEngine>(), sp.GetRequiredService<IEngineProcess>(), sp.GetRequiredService<IGraphicsMemory>(), sp.GetRequiredService<DatasetEditor>(),
            sp.GetRequiredService<IEnginePictures>(), StudioPaths.EngineInputFolder, sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<CaptionWriter>>()));

        // The programs of the user's (#190).
        services.AddSingleton<IProgramCatalog>(sp => new ProgramCatalog(
            sp.GetRequiredService<IProgramSdk>(), sp.GetRequiredService<IGraphicsCards>(), sp.GetRequiredService<IFreeSpace>(),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), () => Path.Combine(Room.BestDrive(), "AI"), sp.GetRequiredService<ILogger<ProgramCatalog>>()));
        services.AddSingleton<IProgramInstaller>(sp => new ProgramInstaller(
            sp.GetRequiredService<IProgramSdk>(), sp.GetRequiredService<InstallTurn>(), sp.GetRequiredService<EngineHistory>(), sp.GetRequiredService<TimeProvider>(),
            logger: sp.GetRequiredService<ILogger<ProgramInstaller>>()));
        return services;
    }
}
