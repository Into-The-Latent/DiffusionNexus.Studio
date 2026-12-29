using System.Diagnostics;
using System.Runtime.Versioning;
using DiffusionNexus.Studio.Core.Tests.Support;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

[SupportedOSPlatform("windows")]
public sealed class EngineFolderTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Read_only_files_go_as_well()
    {
        File.SetAttributes(_folder.File(@"Engine\.git\objects\pack"), FileAttributes.ReadOnly | FileAttributes.Hidden);

        EngineFolder.Delete(_folder.At("Engine")).Should().BeEmpty();

        Directory.Exists(_folder.At("Engine")).Should().BeFalse();
    }

    [Fact]
    public void What_is_held_stays_with_its_folders_and_the_last_file_and_the_rest_goes()
    {
        var held = _folder.File(@"Engine\a\b\held.dll");
        var note = _folder.File(@"Engine\note.json");
        var free = _folder.File(@"Engine\a\free.txt");
        _folder.Folder(@"Engine\empty");
        _folder.File(@"Engine\many\one\two\free.txt");
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            EngineFolder.Held(_folder.At("Engine")).Should().Equal(held);

            EngineFolder.Delete(_folder.At("Engine"), "note.json").Should().ContainSingle().Which.Should().StartWith(held);
        }

        (File.Exists(held), File.Exists(note), File.Exists(free)).Should().Be((true, true, false));
        EngineFolder.Delete(_folder.At("Engine"), "note.json").Should().BeEmpty();
        Directory.Exists(_folder.At("Engine")).Should().BeFalse();
    }

    // ComfyUI started by hand, or a console somebody opened there: no file is held, and Windows does not rename the folder all the same.
    [Fact]
    public async Task A_program_that_works_in_one_of_the_folders_holds_it()
    {
        _folder.File(@"Engine\ComfyUI\main.py");
        var comfy = _folder.At("Engine", "ComfyUI");
        using var console = Process.Start(new ProcessStartInfo("cmd.exe", "/k")
        {
            WorkingDirectory = comfy, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false,
        })!;
        try
        {
            // Its prompt first: a look has the folder open alone for a moment, and a program that starts just then never holds it.
            var prompt = new char[1];
            while (prompt[0] != '>') (await console.StandardOutput.ReadAsync(prompt).AsTask().WaitAsync(Wait.Guard)).Should().Be(1, "the console is still there");

            EngineFolder.Held(_folder.At("Engine")).Should().Equal(comfy);
        }
        finally
        {
            console.Kill();
            await console.WaitForExitAsync();
        }
    }

    // A node pack or the Python folder the user replaced with a link to one of their own.
    [Fact]
    public async Task A_part_that_is_a_link_goes_and_what_it_leads_to_stays()
    {
        var mine = _folder.File(@"Mine\pack\node.py");
        var link = Path.Combine(_folder.Folder(@"Engine\custom_nodes"), "pack");
        await Links.MakeAsync(link, Path.GetDirectoryName(mine)!);

        EngineFolder.Delete(link).Should().BeEmpty();

        (Directory.Exists(link), File.Exists(mine)).Should().Be((false, true));
    }

    // The user moved the whole engine to another drive and left a link in its place: it is still Studio's, its note lies in it.
    [Fact]
    public async Task An_engine_behind_a_link_is_deleted_as_a_whole()
    {
        var note = _folder.File(@"Moved\note.json");
        _folder.File(@"Moved\ComfyUI\main.py");
        await Links.MakeAsync(_folder.At("Engine"), Path.GetDirectoryName(note)!);

        EngineFolder.Delete(_folder.At("Engine"), "note.json").Should().BeEmpty();

        Directory.Exists(_folder.At("Engine")).Should().BeFalse();
        Directory.GetFileSystemEntries(_folder.At("Moved")).Should().BeEmpty();
    }

    [Fact]
    public void A_folder_Windows_does_not_open_stays_and_the_rest_goes()
    {
        var free = _folder.File(@"Engine\z\free.txt");
        var inside = _folder.File(@"Engine\closed\file.txt");
        var closed = Path.GetDirectoryName(inside)!;
        using (var denied = DeniedFolder.Create(closed))
        {
            if (denied is null) return;
            EngineFolder.Delete(_folder.At("Engine"), "note.json").Should().ContainSingle().Which.Should().StartWith(closed);
        }

        (File.Exists(free), File.Exists(inside)).Should().Be((false, true));
    }

    [Theory]
    [InlineData("__version__ = \"0.42.0\"", "0.42.0")]
    [InlineData("# generated\n__version__='1.0'\n", "1.0")]
    [InlineData("nothing", null)]
    [InlineData(null, null)]
    public void ComfyUI_says_its_version_itself(string? text, string? version)
    {
        _folder.Folder("ComfyUI");
        if (text is not null) File.WriteAllText(_folder.At("ComfyUI", "comfyui_version.py"), text);

        EngineFolder.ComfyVersion(_folder.Path).Should().Be(version);
    }
}
