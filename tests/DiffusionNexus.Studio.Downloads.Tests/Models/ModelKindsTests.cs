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
    public void Names()
    {
        ModelKinds.All.Select(ModelKinds.Name).Should().Equal("Checkpoint", "Diffusion model", "VAE", "Text encoder");
        ModelKinds.Name(DownloadKind.Lora).Should().Be("LoRA");
    }

    [Fact]
    public void IsModel_IsEveryKindButALora_AndStudiosOwnTools()
    {
        ModelKinds.IsModel(DownloadKind.Lora).Should().BeFalse();
        ModelKinds.IsModel(DownloadKind.StudioTool).Should().BeFalse();
        ModelKinds.All.Should().OnlyContain(k => ModelKinds.IsModel(k));
        Enum.GetValues<DownloadKind>().Count(ModelKinds.IsModel).Should().Be(4);
    }

    // #82: the dialog's select lists ModelKinds.All, and no folder of the user's gets a tool's file.
    [Fact]
    public void AStudioTool_IsNoModel()
    {
        ModelKinds.All.Should().NotContain(DownloadKind.StudioTool);
        ModelKinds.Name(DownloadKind.StudioTool).Should().Be("Studio tool");
        ((Action)(() => ModelKinds.TargetDirectory(WithModelFolder(@"X:\Models"), DownloadKind.StudioTool, TargetChoice.AsSet))).Should().Throw<ArgumentException>();
        ((Action)(() => _ = new ModelFileHandler(DownloadKind.StudioTool))).Should().Throw<ArgumentException>();
    }

    // The list of downloads stores the names: an older list must still be read.
    [Fact]
    public void TheKinds_AreOnlyEverAppended() =>
        Enum.GetNames<DownloadKind>().Should().Equal("Lora", "Checkpoint", "DiffusionModel", "Vae", "TextEncoder", "StudioTool");

    [Fact]
    public void TargetDirectory_AsSet_IsTheModelFolder()
    {
        var settings = WithModelFolder(@"X:\Models");

        ModelKinds.TargetDirectory(settings, DownloadKind.Checkpoint, TargetChoice.AsSet).Should().Be(@"X:\Models\checkpoints");
        ModelKinds.TargetDirectory(settings, DownloadKind.TextEncoder, TargetChoice.AsSet).Should().Be(@"X:\Models\text_encoders");
    }

    [Fact]
    public void TargetDirectory_Exactly_IsTakenAsItIs()
    {
        ModelKinds.TargetDirectory(WithModelFolder(@"X:\Models"), DownloadKind.Vae, TargetChoice.Exactly(@"Y:\Picked")).Should().Be(@"Y:\Picked");
        ModelKinds.TargetDirectory(WithModelFolder(null), DownloadKind.Vae, TargetChoice.Exactly(@"Y:\Picked")).Should().Be(@"Y:\Picked");
    }

    // #71: another of the user's model folders, chosen in the dialog. The two ticks are a LoRA's.
    [Fact]
    public void TargetDirectory_Below_AFolder_AddsTheKindsSubfolder()
    {
        ModelKinds.TargetDirectory(WithModelFolder(@"X:\Models"), DownloadKind.Vae, TargetChoice.Below(@"Y:\OtherModels", false, false)).Should().Be(@"Y:\OtherModels\vae");
        ModelKinds.TargetDirectory(WithModelFolder(null), DownloadKind.Vae, TargetChoice.Below(@"Y:\OtherModels", true, true)).Should().Be(@"Y:\OtherModels\vae", "the ticks are ignored");
    }

    [Fact]
    public void TargetDirectory_Below_NoFolder_IsTheModelFolder() =>
        ModelKinds.TargetDirectory(WithModelFolder(@"X:\Models"), DownloadKind.Checkpoint, TargetChoice.Below(null, true, true)).Should().Be(@"X:\Models\checkpoints");

    [Fact]
    public void TargetDirectory_NoModelFolder_IsNull()
    {
        ModelKinds.TargetDirectory(WithModelFolder(null), DownloadKind.Checkpoint, TargetChoice.AsSet).Should().BeNull();
        ModelKinds.TargetDirectory(WithModelFolder(null), DownloadKind.Checkpoint, TargetChoice.Below(null, false, false)).Should().BeNull();
        ModelKinds.TargetDirectory(new StudioSettings(UpdateChannel.Stable), DownloadKind.Checkpoint, TargetChoice.AsSet).Should().BeNull();
    }

    [Fact]
    public void Subfolder_OfALora_Throws()
    {
        var act = () => ModelKinds.Subfolder(DownloadKind.Lora);

        act.Should().Throw<ArgumentException>();
    }
}
