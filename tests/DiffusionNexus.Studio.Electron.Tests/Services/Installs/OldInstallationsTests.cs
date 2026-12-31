using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>Which of the old app's installations are offered (#166).</summary>
public sealed class OldInstallationsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dnx-oldinst-").FullName;
    private readonly FakeStudioSettingsStore _store = new();
    private readonly TestLog _log = new();
    private readonly List<LegacyInstallation> _old = [];
    private readonly List<string> _read = [];
    private Exception? _error;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private OldInstallations Sut(bool ownDataFolder = false, string path = @"C:\u\DiffusionNexus\Data\x.db") => new(
        _store, () => Task.FromResult(path), p =>
        {
            _read.Add(p);
            return _error is null ? Task.FromResult<IReadOnlyList<LegacyInstallation>>(_old) : Task.FromException<IReadOnlyList<LegacyInstallation>>(_error);
        }, ownDataFolder, @"C:\u", _log.For<OldInstallations>());

    private string Folder(string name, params string[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        foreach (var file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), "");
        }

        return folder;
    }

    [Fact]
    public async Task OfferedAre_ThoseThatAreThere_CanBeStarted_AndAreNotInTheList()
    {
        var known = Folder("known", "run.bat");
        _store.Settings = _store.Settings with { Installations = [new InstallationSetting("a", "Known", known, "ComfyUi", "run.bat")] };
        var toolkit = Folder("tk", "run.py", @"toolkit\x", @"ui\package.json", "run_windows.bat");
        _old.AddRange(
        [
            new("Known", known + @"\", InstallationKind.ComfyUi, null, false),
            new("Gone", Path.Combine(_root, "gone"), InstallationKind.ComfyUi, "run.bat", false),
            new("Empty", Folder("empty"), InstallationKind.ComfyUi, null, false),
            new("Mine", Folder("c", "run.bat", "own.bat"), InstallationKind.ComfyUi, "own.bat", true),
            new("", Folder("d", "run.bat"), InstallationKind.Other, "gone.bat", false),
            new("Trainer", toolkit, InstallationKind.AiToolkit, "run_windows.bat", true),
            new("Twice", toolkit, InstallationKind.AiToolkit, null, false),
        ]);

        (await Sut().FindAsync()).Should().Equal(
            new OldInstallation(new("", "Mine", Path.Combine(_root, "c"), InstallationKind.ComfyUi, "own.bat")), new OldInstallation(new("", "d", Path.Combine(_root, "d"), InstallationKind.Other, "run.bat"), IsOtherScript: true),
            new OldInstallation(new("", "Trainer", toolkit, InstallationKind.AiToolkit, null, true)));
    }

    // A script nobody knows may do anything. The user says which one it is.
    [Fact]
    public async Task WhenNobodyCanTellWhatStartsIt_NothingIsChosen()
    {
        _old.AddRange([new("None", Folder("n", "alpha.bat", "beta.bat"), InstallationKind.ComfyUi, null, false), new("Gone", Folder("g", "alpha.bat", "beta.bat"), InstallationKind.ComfyUi, "own.bat", false)]);
        (await Sut().FindAsync()).Select(o => (o.Installation.Script, o.IsWithoutScript)).Should().Equal((null, true), (null, true));
    }

    // As the old app has them: a whole path for one that was picked, a bare name for one beside ComfyUI's own folder.
    [Fact]
    public async Task ItsScript_IsFoundHoweverTheOldAppWroteIt()
    {
        var package = Folder("p", "run_cpu.bat", "run_nvidia_gpu.bat", @"python_embeded\x", @"ComfyUI\comfy\x");
        var other = Folder("o", "run.bat", @"tools\own.bat");
        _old.AddRange([new("Up", Path.Combine(package, "ComfyUI"), InstallationKind.ComfyUi, "run_cpu.bat", false), new("Whole", other, InstallationKind.ComfyUi, Path.Combine(other, "tools", "own.bat"), false)]);
        (await Sut().FindAsync()).Select(o => (o.Installation.Script, o.IsOtherScript)).Should().Equal((@"..\run_cpu.bat", false), (@"tools\own.bat", false));
    }

    [Fact]
    public async Task OnceAnswered_NothingIsReadAnyMore()
    {
        _old.Add(new("Mine", Folder("c", "run.bat"), InstallationKind.ComfyUi, null, true));
        var sut = Sut();
        (await sut.FindAsync()).Should().ContainSingle();
        await sut.SettleAsync();
        (await sut.FindAsync()).Should().BeEmpty();
        _read.Should().ContainSingle();

        _store.SaveError = new IOException("disk");
        await sut.Invoking(s => s.SettleAsync()).Should().ThrowAsync<InstallationException>().WithMessage("The settings could not be saved: disk");
    }

    // A check of Studio must not find the owner's own programs.
    [Fact]
    public async Task ARunWithADataFolderOfItsOwn_NeverReadsTheUsualPlace()
    {
        await Sut(ownDataFolder: true).FindAsync();
        _read.Should().BeEmpty();
        await Sut(ownDataFolder: true, path: @"X:\scratch\Data\x.db").FindAsync();
        _read.Should().Equal(@"X:\scratch\Data\x.db");
    }

    [Fact]
    public async Task WhatCannotBeRead_IsNotOffered_AndIsInTheLog()
    {
        _error = new IOException(@"X:\secret");
        var sut = Sut();
        (await sut.FindAsync()).Should().BeEmpty();
        (await sut.FindAsync()).Should().BeEmpty();
        _log.Messages.Should().ContainSingle();
        _log.Line("The old app's installations could not be read.");
        _log.NoMessageHolds("secret");
    }
}
