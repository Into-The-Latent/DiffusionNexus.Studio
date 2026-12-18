using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Models;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Models;

/// <summary>The model kinds of #46: their names, ComfyUI's subfolders and the folder a file of a kind goes to.</summary>
public sealed class ModelKindsTests
{
    private static StudioSettings WithModelFolder(string? folder) => new(
        UpdateChannel.Stable,
        Imported: ImportedSettings.None with
        {
            BaseModelFolders = folder is null ? [] : [new BaseModelFolderSetting(folder, Enabled: true, IsDefault: true)],
        });

    [Fact]
    public void Subfolders_AreComfyUIs()
    {
        ModelKinds.All.Should().Equal(DownloadKind.Checkpoint, DownloadKind.DiffusionModel, DownloadKind.Vae, DownloadKind.TextEncoder);
        ModelKinds.All.Select(ModelKinds.Subfolder).Should().Equal("checkpoints", "diffusion_models", "vae", "text_encoders");
    }

    [Fact]
    public void Names_AndPlurals()
    {
        ModelKinds.All.Select(ModelKinds.Name).Should().Equal("Checkpoint", "Diffusion model", "VAE", "Text encoder");
        ModelKinds.All.Select(ModelKinds.Plural).Should().Equal("Checkpoints", "Diffusion models", "VAEs", "Text encoders");
        ModelKinds.Name(DownloadKind.Lora).Should().Be("LoRA");
    }

    [Fact]
    public void IsModel_IsEveryKindButALora()
    {
        ModelKinds.IsModel(DownloadKind.Lora).Should().BeFalse();
        ModelKinds.All.Should().OnlyContain(k => ModelKinds.IsModel(k));
    }

    [Fact]
    public void TargetDirectory_IsTheModelFolderPlusTheSubfolder()
    {
        var settings = WithModelFolder(@"X:\Models");

        ModelKinds.TargetDirectory(settings, DownloadKind.Checkpoint, null).Should().Be(@"X:\Models\checkpoints");
        ModelKinds.TargetDirectory(settings, DownloadKind.TextEncoder, null).Should().Be(@"X:\Models\text_encoders");
    }

    [Fact]
    public void TargetDirectory_APickedFolder_IsTakenAsItIs()
    {
        ModelKinds.TargetDirectory(WithModelFolder(@"X:\Models"), DownloadKind.Vae, @"Y:\Picked").Should().Be(@"Y:\Picked");
        ModelKinds.TargetDirectory(WithModelFolder(null), DownloadKind.Vae, @"Y:\Picked").Should().Be(@"Y:\Picked");
    }

    [Fact]
    public void TargetDirectory_NoModelFolder_IsNull()
    {
        ModelKinds.TargetDirectory(WithModelFolder(null), DownloadKind.Checkpoint, null).Should().BeNull();
        ModelKinds.TargetDirectory(new StudioSettings(UpdateChannel.Stable), DownloadKind.Checkpoint, null).Should().BeNull();
    }

    [Fact]
    public void Subfolder_OfALora_Throws()
    {
        var act = () => ModelKinds.Subfolder(DownloadKind.Lora);

        act.Should().Throw<ArgumentException>();
    }
}
