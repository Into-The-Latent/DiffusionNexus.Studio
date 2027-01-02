using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>The dataset pages over real folders in the temp folder, as Program.cs wires them; only the desktop is a fake.</summary>
public abstract class DatasetPagesContext : BunitContext
{
    internal DatasetFixture Fixture { get; } = new();

    internal FakeStudioSettingsStore Settings { get; } = new();

    internal FakeContentModeService Mode { get; } = new() { Mode = ContentMode.Nsfw };

    internal FakeDesktopShell Shell { get; } = new();

    /// <summary>For the Image Comparer (#113): what the library says about pictures that are in no dataset.</summary>
    internal FakeGalleryMarks Marks { get; } = new();

    internal FakeStudioDatabase Database { get; } = new();

    /// <summary>Studio's engine (#117): none is installed, unless a test says so.</summary>
    internal FakeEngine TheEngine { get; } = new() { Current = EngineStates.None };

    internal FakeCaptionWriter Writer { get; } = new();

    /// <summary>The check before a training (#139).</summary>
    internal FakeDatasetChecks Checks { get; } = new();

    /// <summary>What the tagger saw (#141): nothing, unless a test puts it there.</summary>
    internal DiffusionNexus.Studio.Electron.Services.Datasets.Checking.TaggerScores Scores { get; }

    /// <summary>AI-Toolkit (#147), with one job that can be a template.</summary>
    internal FakeAiToolkit Toolkit { get; }

    /// <summary>What the footer knows of the trainings (#151): none, unless a test says so.</summary>
    internal FakeTrainingWatch Watch { get; } = new();

    /// <summary>Set before the first page: the real one, where the two have to be seen together.</summary>
    internal Func<IServiceProvider, DiffusionNexus.Studio.Electron.Services.Training.ITrainingWatch>? WatchInstead { get; set; }

    /// <summary>The user's AI programs (#166): the real list, over programs that run because a test says so.</summary>
    internal FakeStartedPrograms Programs { get; } = new();

    internal FakeLocalPages LocalPages { get; } = new();

    internal FakeUpdater Updater { get; } = new();

    internal DiffusionNexus.Studio.Electron.Services.Installs.Installations Installations { get; }

    /// <summary>Where a trained LoRA goes.</summary>
    internal FakeLoraLibrary Loras { get; } = new();

    /// <summary>What "Add to my LoRAs…" writes into the log.</summary>
    internal DiffusionNexus.Studio.Tests.Support.TestLog DialogLog { get; } = new();

    internal DiffusionNexus.Studio.Tests.Support.TestLog CompareLog { get; } = new();

    internal Mock<DiffusionNexus.Studio.Civitai.ICivitaiBaseModelCatalog> BaseModels { get; } = new();

    /// <summary>Civitai's trainer (#182), made up. No key is saved, unless a test does it.</summary>
    internal FakeCivitaiTraining Civitai { get; } = new();

    /// <summary>Set before the first page: what the window asks in its place.</summary>
    internal Func<IServiceProvider, DiffusionNexus.Studio.Civitai.Training.ICivitaiTraining>? CivitaiInstead { get; set; }

    internal Settings.SettingsSectionContext.ReversingProtector KeyProtector { get; } = new();

    internal Settings.SettingsSectionContext.FakeApiKeyCheck KeyCheck { get; } = new();

    /// <summary>Set before the page is opened: what stands in for <see cref="Keys"/>.</summary>
    internal IApiKeys? KeysInstead { get; set; }

    internal ApiKeys Keys { get; }

    /// <summary>What the pages tell the time by. A test's own one is a field with an initializer: it is asked for before the test's constructor runs.</summary>
    protected virtual TimeProvider Clock => TimeProvider.System;

    /// <summary>Set before the first page: what the pages get instead of the list that reads the folders.</summary>
    internal IDatasetList? ListInstead { get; set; }

    protected DatasetPagesContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Settings.Settings = Fixture.StudioSettings();

        Toolkit = new FakeAiToolkit(new(Path.Combine(Fixture.Other, "toolkit", "output"), Path.Combine(Fixture.Other, "toolkit", "datasets")));
        Services.AddSingleton<DiffusionNexus.Studio.Core.Training.IAiToolkit>(Toolkit);
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Training.ITrainings, DiffusionNexus.Studio.Electron.Services.Training.Trainings>();

        Services.AddSingleton(sp => WatchInstead?.Invoke(sp) ?? Watch);
        Services.AddSingleton<DiffusionNexus.Studio.Data.Library.ILoraLibrary>(Loras);
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Training.TrainedLoras>();
        BaseModels.Setup(c => c.GetBaseModelsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(["Flux.1 D", "Illustrious", "SDXL 1.0"]);
        Services.AddSingleton(BaseModels.Object);
        Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<DiffusionNexus.Studio.Electron.Components.Pages.Datasets.TrainedDialog>>(DialogLog.For<DiffusionNexus.Studio.Electron.Components.Pages.Datasets.TrainedDialog>());
        Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<DiffusionNexus.Studio.Electron.Components.Pages.Datasets.CompareTrainings>>(CompareLog.For<DiffusionNexus.Studio.Electron.Components.Pages.Datasets.CompareTrainings>());

        Services.AddSingleton<IStudioSettingsStore>(Settings);
        Installations = new(Settings, Programs, LocalPages, Toolkit, Updater, new FakeInstaller(), new(Path.Combine(Fixture.Other, "installing")), new(), Clock, new(), Path.Combine(Fixture.Other, "programs"), _ => true);
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Installs.IInstallations>(Installations);
        Keys = new ApiKeys(Settings, KeyProtector, new DiffusionNexus.Studio.Core.Logging.LogSecrets());
        Services.AddSingleton<IApiKeys>(_ => KeysInstead ?? Keys);
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Accounts.IApiKeyCheck>(KeyCheck);
        Services.AddSingleton(sp => CivitaiInstead?.Invoke(sp) ?? Civitai);
        Services.AddSingleton<IContentModeService>(Mode);
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Console.ConsolePanelState>();
        Services.AddSingleton<IDesktopShell>(Shell);
        Services.AddSingleton<IRecycleBin>(Fixture.Bin);
        Scores = new DiffusionNexus.Studio.Electron.Services.Datasets.Checking.TaggerScores(Path.Combine(Fixture.Other, "checks"), "made");
        Services.AddSingleton(Scores);
        Services.AddScoped<NewSetErrand>();
        Services.AddSingleton<DatasetReader>();
        Services.AddSingleton<DatasetEditor>();
        Services.AddSingleton(sp => new DatasetImport(sp.GetRequiredService<DatasetEditor>(), Path.Combine(Fixture.Other, "import")));
        Services.AddSingleton<IPngMaker, SkiaPngMaker>();
        Services.AddSingleton<DatasetExport>();
        Services.AddSingleton(sp => ListInstead ?? ActivatorUtilities.CreateInstance<DatasetList>(sp));
        Services.AddSingleton<DatasetMediaKeys>();
        Services.AddSingleton(new DatasetPreviews(Fixture.Previews));
        Services.AddSingleton<DiffusionNexus.Studio.Data.Library.IGalleryMarks>(Marks);
        Services.AddSingleton<DiffusionNexus.Studio.Data.Store.IStudioDatabase>(Database);
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Comparing.ComparerSession>();
        Services.AddSingleton<DiffusionNexus.Studio.Engine.IEngine>(TheEngine);
        Services.AddSingleton<DiffusionNexus.Studio.Engine.Captions.ICaptionWriter>(Writer);
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Datasets.Checking.IDatasetChecks>(Checks);
        Services.AddSingleton(Clock);
        Services.AddScoped<PageSearch>();
        Services.AddScoped<WindowFocus>();
        Services.AddScoped<DockedViewerHost>();
        Services.AddSingleton(new ViewerSessions());
        Services.AddSingleton<IViewerWindowHost>(new NullViewerWindowHost());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    /// <summary>The page under the header's outlet, as the layout renders it.</summary>
    protected IRenderedComponent<IComponent> RenderWithHeader<TPage>(Action<Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder>? attributes = null)
        where TPage : IComponent => Render(b =>
    {
        b.OpenElement(0, "header");
        b.OpenComponent<SectionOutlet>(1);
        b.AddAttribute(2, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
        b.CloseComponent();
        b.CloseElement();
        b.OpenComponent<TPage>(3);
        attributes?.Invoke(b);
        b.CloseComponent();
    });

    /// <summary>
    /// Finds an element and uses it in one go on the renderer's dispatcher: the pages also render by themselves (a look at
    /// the folders ended), and a render in between would leave the test with an element that is gone.
    /// </summary>
    protected static void Do<T>(IRenderedComponent<T> cut, Action act) where T : IComponent => cut.InvokeAsync(act).GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;

        Installations.Dispose();
        Fixture.Dispose();
    }
}
