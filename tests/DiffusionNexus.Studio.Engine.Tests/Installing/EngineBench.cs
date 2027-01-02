using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Tests.Captions;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

/// <summary>The engine's door with everything behind it that would touch the PC replaced.</summary>
internal sealed class EngineBench : IDisposable
{
    public TempFolder Folder { get; } = new();

    /// <summary>Not in <see cref="Folder"/>: the tests of the removal count what is left there.</summary>
    public TempFolder HistoryFolder { get; } = new();
    public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
    public TestLog Log { get; } = new();
    public FakeSdk Sdk { get; } = new();
    public FakeEngineProcess Process { get; } = new();
    public FakeCards Cards { get; } = new();
    public FakeModel Model { get; } = new();
    public FakeSpace Space { get; } = new();
    public FakeMemory Memory { get; } = new();
    public FakeStudioSettingsStore Settings { get; } = new();
    public InstallTurn Turn { get; } = new();
    public EngineHost Host { get; private set; }

    /// <summary>The Installer SDK's own, in the test's folder: what the installer would read there.</summary>
    public IInstallHistory History { get; }

    public EngineBench()
    {
        History = new FileInstallHistory(new InstallHistoryOptions { Folder = HistoryFolder.At("runs") });
        Host = NewHost();
    }

    /// <summary>The recorded tries, the oldest first.</summary>
    public async Task<List<InstallRunEntry>> RunsAsync() => [.. (await History.ListAsync()).Reverse()];

    public string Engine => Folder.At("DiffusionNexusEngine");

    public string Comfy => Path.Combine(Engine, "ComfyUI");

    /// <summary>Studio is started again: everything in memory is gone.</summary>
    public EngineHost Restart()
    {
        Host.Dispose();
        return Host = NewHost();
    }

    private EngineHost NewHost()
    {
        var check = new EngineCheck(Sdk, Cards, Model, Space, Folder.At("DiffusionNexusEngine"), @"C:\Windows-Test", Log.For<EngineCheck>());
        return new EngineHost(check, new EngineInstaller(
                Sdk, Process, Model, check, Memory, new EngineHistory(History, new InstallRunApp("DiffusionNexus Studio", "9.8.7"), Log.Secrets, Clock), Turn, Folder.At("input"), Clock,
                Log.For<EngineInstaller>()),
            new EngineRemoval(Sdk, Model, Clock, Log.For<EngineRemoval>()),
            new ModelChanger(Sdk, Process, Model, check, Memory, Folder.At("input"), Clock, Log.For<ModelChanger>()), Process, Settings, Folder.At("input"), Clock, Log.For<EngineHost>());
    }

    public async Task<EngineOffer> InstallAsync()
    {
        var offer = await Host.OfferAsync(null);
        Host.Install(offer);
        return offer;
    }

    /// <summary>Installs it to its end, whatever that is.</summary>
    public async Task<EngineState> InstalledAsync()
    {
        await InstallAsync();
        return await EndedAsync();
    }

    public async Task<EngineState> EndedAsync()
    {
        await Wait.Until(() => Host.Current.Stage is not (EngineStage.Installing or EngineStage.NotLooked), "the installation's end");
        return Host.Current;
    }

    public EngineNote Note => EngineNote.Read(Engine)!;

    public void Dispose()
    {
        Host.Dispose();
        foreach (var file in Directory.EnumerateFiles(Folder.Path, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Folder.Dispose();
        HistoryFolder.Dispose();
    }
}
