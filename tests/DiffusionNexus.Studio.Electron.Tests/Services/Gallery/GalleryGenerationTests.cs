using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>What the viewer's panel says of what the readers gave (#78).</summary>
public class GalleryGenerationTests
{
    private static GenerationRead Of(ImageRecipeData data, double? denoise = null) => new(data, denoise, GenerationReadState.Read, null);

    private static GenerationInfo InfoOf(ImageRecipeData data) => GalleryGeneration.InfoOf(Of(data), null);

    [Fact]
    public void EveryValue_HasItsPlace()
    {
        var info = GalleryGeneration.InfoOf(Of(new ImageRecipeData
        {
            Prompt = "a fox", NegativePrompt = "blurry", Checkpoint = "sdxl.safetensors", Vae = "vae.safetensors", Sampler = "euler", Scheduler = "karras",
            Steps = 25, Cfg = 6.5, Guidance = 3.5, Seed = 42, Loras = [new RecipeLoraUse("ink", @"style\ink.safetensors", 0.8, "abc")]
        }, 0.55), (1328, 885));

        info.SaysTheSameAs(new GenerationInfo("a fox", "blurry", "sdxl.safetensors", [new("ink", "0.80")], 42, 1328, 885,
            "euler", "karras", 25, 6.5, 3.5, 0.55)).Should().BeTrue();
    }

    [Fact]
    public void WhatWasNotRead_IsNothing()
    {
        InfoOf(new ImageRecipeData { Seed = 7 }).Should().Be(InfoOf(new ImageRecipeData { Seed = 7 }), "without LoRAs two infos are equal as they are");

        var info = InfoOf(new ImageRecipeData { Vae = "vae.safetensors" });
        info.IsEmpty.Should().BeTrue("the panel has no row for a VAE");
        info.Note.Should().BeNull();
    }

    [Fact]
    public void ANegativePromptTheWorkflowZeroesOut_IsNone() =>
        InfoOf(new ImageRecipeData { NegativePrompt = "a copy of the prompt", NegativeZeroedOut = true }).NegativePrompt.Should().BeNull();

    [Fact]
    public void ALora_HasItsNameAndEveryWeight()
    {
        InfoOf(new ImageRecipeData
        {
            Loras =
            [
                new("ink", null, 0.8, null),
                new("wan", null, 1, null, null, [1, 0.5]),
                new("half known", null, 0.75, null, null, [0.75, null]),
                new("no weight", null, null, null),
                new(" ", @"Krea2\Style\AIM-KREA-V1.safetensors", -1.9, null)
            ]
        }).Loras.Should().Equal(
            new GenerationLora("ink", "0.80"), new GenerationLora("wan", "1.00, 0.50"), new GenerationLora("half known", "0.75, unknown"),
            new GenerationLora("no weight", null), new GenerationLora("AIM-KREA-V1", "-1.90"));
    }

    // The empty row of a loader node, which is switched on all the same (review round 1).
    [Fact]
    public void TheLoraNone_IsNoLora()
    {
        InfoOf(new ImageRecipeData { Loras = [new("None", "None", 1, null), new("ink", null, 0.8, null), new(" none ", null, 1, null), new("", null, 1, null)] })
            .Loras.Should().Equal(new GenerationLora("ink", "0.80"));
        InfoOf(new ImageRecipeData { Loras = [new("None", "None", 1, null)] }).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void AWeightThatIsNoNumber_IsUnknown()
    {
        InfoOf(new ImageRecipeData { Loras = [new("ink", null, double.NaN, null), new("wan", null, 1, null, null, [1, double.PositiveInfinity])] })
            .Loras.Should().Equal(new GenerationLora("ink", null), new GenerationLora("wan", "1.00, unknown"));
    }

    [Theory]
    [InlineData(GenerationReadState.NoData, false, null, "No generation data in this file")]
    [InlineData(GenerationReadState.KindNotRead, false, null, "Studio cannot read generation data from this kind of file.")]
    [InlineData(GenerationReadState.NotReadable, true, "Access to the path 'x.png' is denied.", "The file could not be read: Access to the path 'x.png' is denied.")]
    [InlineData(GenerationReadState.NotReadable, false, "The ComfyUI workflow in the file could not be read ('N' is an invalid start of a value. Path: $.1).", "The generation data in this file could not be read.")]
    [InlineData(GenerationReadState.TookTooLong, false, "Reading the generation data took too long.", "The generation data in this file could not be read.")]
    public void WithoutAValue_ThePanelSaysWhy(GenerationReadState state, bool isFileFault, string? error, string note)
    {
        var info = GalleryGeneration.InfoOf(new GenerationRead(new ImageRecipeData(), null, state, error, isFileFault), (4, 3));

        info.Note.Should().Be(note);
        (info with { Note = null }).IsEmpty.Should().BeTrue("the sentence stands alone, without a size");
    }

    [Fact]
    public void TwoInfos_AreComparedLoraByLora()
    {
        ImageRecipeData Data(double weight) => new() { Prompt = "a fox", Loras = [new("ink", null, weight, null)] };

        InfoOf(Data(0.8)).SaysTheSameAs(InfoOf(Data(0.8))).Should().BeTrue();
        InfoOf(Data(0.8)).SaysTheSameAs(InfoOf(Data(0.5))).Should().BeFalse();
        InfoOf(Data(0.8)).SaysTheSameAs(InfoOf(Data(0.8)) with { Prompt = "a cat" }).Should().BeFalse();
        InfoOf(Data(0.8)).SaysTheSameAs(null).Should().BeFalse();
    }
}
