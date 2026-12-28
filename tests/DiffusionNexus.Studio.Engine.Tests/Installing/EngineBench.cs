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
    public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
    public TestLog Log { get; } = new();
    public FakeSdk Sdk { get; } = new();
    public FakeEngineProcess Process { get; } = new();
    public FakeCards Cards { get; } = new();
    public FakeModel Model { get; } = new();
    public FakeSpace Space { get; } = new();
    public FakeMemory Memory { get; } = new();
    public FakeStudioSettingsStore Settings { get; } = new();
    public EngineHost Host { get; private set; }

    public EngineBench() => Host = NewHost();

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
        return new EngineHost(check, new EngineInstaller(Sdk, Process, Model, check, Memory, Folder.At("input"), Clock, Log.For<EngineInstaller>()),
            new EngineRemoval(Sdk, Model, Clock, Log.For<EngineRemoval>()), Process, Settings, Folder.At("input"), Clock, Log.For<EngineHost>());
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
    }
}
