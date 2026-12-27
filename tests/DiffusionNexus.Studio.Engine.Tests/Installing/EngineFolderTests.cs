using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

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
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            EngineFolder.Held(_folder.At("Engine")).Should().Equal(held);

            EngineFolder.Delete(_folder.At("Engine"), "note.json").Should().ContainSingle().Which.Should().StartWith(held);
        }

        (File.Exists(held), File.Exists(note), File.Exists(free)).Should().Be((true, true, false));
        EngineFolder.Delete(_folder.At("Engine"), "note.json").Should().BeEmpty();
        Directory.Exists(_folder.At("Engine")).Should().BeFalse();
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
