using DiffusionNexus.Studio.Downloads.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>
/// The old app's tests of the A1111 / Forge parameters text (its <c>A1111LoraNormalizationTests</c> and the parsing part
/// of <c>A1111MetadataFormatterTests</c>). The old ones read the text from a PNG through the parser's instance method, which
/// hands a <c>parameters</c> chunk to <see cref="A1111Parameters.ParseA1111Parameters"/>; here the text goes in directly. The
/// tests that round-trip through the Distiller's formatter stay behind with it.
/// </summary>
public sealed class A1111ParametersTests
{
    // The exact golden string the AI2Go "Save Metadata (Civitai)" node writes (tests/test_a1111.py).
    private const string AI2GoGolden =
        "a red fox, 8k <lora:styleLora:0.8>\n" +
        "Negative prompt: blurry\n" +
        "Steps: 30, Sampler: DPM++ 2M Karras, CFG scale: 6.5, Seed: 12345, Size: 1024x1024, " +
        "Model hash: a1b2c3d4e5, Model: myCkpt, Lora hashes: \"styleLora: 1122aabbcc\", Version: ComfyUI";

    [Fact]
    public void Parses_ai2go_golden_with_clean_prompt_and_extracted_lora()
    {
        var data = A1111Parameters.ParseA1111Parameters(AI2GoGolden, "a.png", 0, 0);

        data.HasData.Should().BeTrue();
        data.PositivePrompt.Should().Be("a red fox, 8k");     // <lora:...> removed
        data.PositivePrompt.Should().NotContain("<lora:");
        data.NegativePrompt.Should().Be("blurry");
        data.Loras.Select(l => (l.Name, l.StrengthModel)).Should().Equal(("styleLora", 0.8));
        data.Steps.Should().Be(30);
        data.Cfg.Should().Be(6.5);
        data.Seed.Should().Be(12345);
        data.SamplerName.Should().Be("DPM++ 2M Karras");
        data.Checkpoint.Should().Be("myCkpt");
    }

    [Fact]
    public void Parse_reads_distilled_cfg_scale_as_the_guidance()
    {
        var data = A1111Parameters.ParseA1111Parameters(
            "cat\nNegative prompt: \nSteps: 8, Sampler: Euler, CFG scale: 1, Distilled CFG Scale: 3.5, Seed: 1", null, 0, 0);

        data.Guidance.Should().Be(3.5);
        data.Cfg.Should().Be(1);
    }

    [Fact]
    public void Parse_without_distilled_cfg_scale_has_no_guidance()
    {
        A1111Parameters.ParseA1111Parameters("cat\nSteps: 8, CFG scale: 7, Seed: 1", null, 0, 0).Guidance.Should().BeNull();
    }
}
