using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Training;

/// <summary>Which base model a trained LoRA is for, in Civitai's words. A wrong one puts it into a wrong folder, so only what is certain is said.</summary>
public class TrainedModelsTests
{
    private static JsonObject Config(string? model, string? arch) => new()
    {
        ["config"] = new JsonObject { ["process"] = new JsonArray(new JsonObject { ["model"] = new JsonObject { ["name_or_path"] = model, ["arch"] = arch } }) }
    };

    [Theory]
    [InlineData("black-forest-labs/FLUX.1-dev", "flux", "Flux.1 D")]
    [InlineData("black-forest-labs/flux.1-schnell", "flux", "Flux.1 S")]
    [InlineData("stabilityai/stable-diffusion-xl-base-1.0", "sdxl", "SDXL 1.0")]
    [InlineData("stable-diffusion-v1-5/stable-diffusion-v1-5", "sd15", "SD 1.5")]
    [InlineData("Tongyi-MAI/Z-Image-Turbo", "zimage:turbo", "ZImageTurbo")]
    [InlineData("Tongyi-MAI/Z-Image", "zimage", "ZImageBase")]
    [InlineData(@"D:\models\my-qwen", "qwen_image:2512", "Qwen")]
    [InlineData("somebody/wan", "wan22_14b_i2v", "Wan Video 2.2 I2V-A14B")]
    [InlineData("somebody/wan", "wan22_14b:t2v", "Wan Video 2.2 T2V-A14B")]
    public void WhatIsCertain_IsSaid(string model, string arch, string expected) => TrainedModels.BaseModelOf(Config(model, arch)).Should().Be(expected);

    // Pony, Illustrious and NoobAI are trained as "sdxl" with their own checkpoint.
    [Theory]
    [InlineData(@"D:\models\ponyDiffusionV6XL.safetensors", "sdxl")]
    [InlineData("OnomaAIResearch/Illustrious-xl-early-release-v0", "sdxl")]
    [InlineData("somebody/dream", "sd15")]
    [InlineData("somebody/flux-krea", "flux")]
    [InlineData("somebody/z", "zimage")]
    [InlineData("a", "a_model_of_tomorrow")]
    [InlineData(null, null)]
    public void WhatIsNot_IsLeftToTheUser(string? model, string? arch) => TrainedModels.BaseModelOf(Config(model, arch)).Should().BeNull();

    [Fact]
    public void AConfigOfAnotherShape_IsNoError()
    {
        TrainedModels.BaseModelOf(null).Should().BeNull();
        TrainedModels.BaseModelOf(new JsonObject { ["config"] = 3 }).Should().BeNull();
        TrainedModels.BaseModelOf(new JsonObject { ["config"] = new JsonObject { ["process"] = new JsonArray(new JsonObject { ["model"] = new JsonObject { ["arch"] = 7 } }) } }).Should().BeNull();
    }
}
