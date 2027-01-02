using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Installs;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;

/// <summary>The pages of the installations (#166) over the real service; only Windows and the programs are made up.</summary>
public abstract class InstallationsContext : InstallerManagerContext
{
    internal const string ToolkitPage = "http://127.0.0.1:8675";

    internal string Root { get; } = Directory.CreateTempSubdirectory("dnx-installpages-").FullName;

    internal FakeStudioSettingsStore Store { get; } = new();

    internal FakeStartedPrograms Programs { get; } = new();

    internal FakeLocalPages Pages { get; } = new();

    internal FakeAiToolkit Toolkit { get; } = new(new ToolkitFolders(@"X:\sets", @"X:\out"));

    internal FakeUpdater Updater { get; } = new();

    internal FakeInstaller Installing { get; } = new();

    internal FakeProgramCatalog Catalog { get; } = new();

    internal FakeContentModeService Mode { get; } = new() { Mode = ContentMode.Nsfw };

    internal FakeOldInstallations Old { get; } = new();

    internal ConsolePanelState Panel { get; } = new();

    internal StudioLog StudioLines { get; } = new();

    internal Installations Sut { get; private set; } = null!;

    protected override void AddMore()
    {
        Sut = Again();
        Programs.Ended = Pages.Answering.Clear;
        Services.AddSingleton<IInstallations>(Sut);
        Services.AddSingleton<DiffusionNexus.Studio.Engine.Programs.IProgramCatalog>(Catalog);
        Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager.InstallSettingsPage>>(Log.For<DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager.InstallSettingsPage>());
        Services.AddSingleton<IContentModeService>(Mode);
        Services.AddSingleton<IOldInstallations>(Old);
        Services.AddSingleton(Panel);
        Services.AddScoped<ProgramEnding>();
        Services.AddSingleton(StudioLines);
        Services.AddSingleton(new LogFile(StudioLines, new LogSecrets(), Path.Combine(Root, "logs"), TimeProvider.System));
    }

    /// <summary>Studio as it is at its next start.</summary>
    internal Installations Again() =>
        new Installations(Store, Programs, Pages, Toolkit, Updater, Installing, new PendingInstalls(Path.Combine(Root, "installing")), new GalleryFolderChanges(), Clock, Log.Secrets, Path.Combine(Root, "out"), _ => true, Log.For<Installations>());

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing || !Directory.Exists(Root)) return;

        Sut.EndInstallingAsync().GetAwaiter().GetResult();
        Sut.Dispose();
        Directory.Delete(Root, recursive: true);
    }

    internal string Folder(string name, params string[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
        foreach (var file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), "");
        }

        return folder;
    }

    internal string ToolkitFolder(string name = "Trainer") => Folder(name, "run.py", @"ui\package.json", @"toolkit\x", "Start-AI-Toolkit.bat", "F-This-Noise.bat");

    internal Task<string> AddToolkit(string name = "Trainer") => Sut.AddAsync(new Installation("", name, ToolkitFolder(name), InstallationKind.AiToolkit, null));

    internal Task<string> AddComfy(string name = "Comfy") => Sut.AddAsync(new Installation("", name, Folder(name, "run.bat", @"comfy\x"), InstallationKind.ComfyUi, "run.bat"));

    internal async Task Later(int seconds)
    {
        Clock.Advance(TimeSpan.FromSeconds(seconds));
        await Sut.Settled;
    }

    /// <summary>The question before a training is ended; it is the layout's.</summary>
    internal IRenderedComponent<ProgramEnd> Question => _question ??= Render<ProgramEnd>();

    private IRenderedComponent<ProgramEnd>? _question;

    internal static IElement Button<T>(IRenderedComponent<T> cut, string text, string within = "") where T : IComponent =>
        cut.FindAll($"{within} button".Trim()).First(b => b.TextContent.Trim() == text);

    // The clock moves between two clicks: a second one at once is taken for a double-click.
    internal Task Click<T>(IRenderedComponent<T> cut, string text, string within = "") where T : IComponent
    {
        Clock.Advance(TimeSpan.FromMilliseconds(500));
        return cut.InvokeAsync(() => Button(cut, text, within).ClickAsync(new()));
    }

    internal sealed class FakeOldInstallations : IOldInstallations
    {
        public List<OldInstallation> Found { get; } = [];

        public int Settled { get; private set; }

        /// <summary>They are found when this is over.</summary>
        public Task Until { get; set; } = Task.CompletedTask;

        public async Task<IReadOnlyList<OldInstallation>> FindAsync()
        {
            await Until;
            return Settled > 0 ? [] : [.. Found];
        }

        public Task SettleAsync()
        {
            Settled++;
            return Task.CompletedTask;
        }
    }
}
