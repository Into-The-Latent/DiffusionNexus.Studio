using DiffusionNexus.Studio.Electron.Components.Pages.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Recipes;

/// <summary>
/// A shown prompt names no LoRA while a row is masked (#69, D11): every <c>&lt;lora:name…&gt;</c>, <c>&lt;lyco:…&gt;</c> and
/// <c>&lt;hypernet:…&gt;</c> tag loses its name, by the tag's syntax alone; nothing else in the text is touched.
/// </summary>
public sealed class RecipeTagNamesTests
{
    public static TheoryData<string, string> Tags => new()
    {
        { "a cat <lora:mihaila_krea_v2:0.8> on a roof", "a cat <lora:…:0.8> on a roof" },
        { "<lora:one:1>, <lora:two:0.5> and <lora:three:0.2>", "<lora:…:1>, <lora:…:0.5> and <lora:…:0.2>" },
        { "<LoRA:X:1>", "<LoRA:…:1>" },
        { "<lora:Mihaila Krea v2.1.safetensors:0.75>", "<lora:…:0.75>" },
        { "<lora:mihaila>", "<lora:…>" },
        { "<lyco:velvet:0.6>", "<lyco:…:0.6>" },
        { "<hypernet:velvet:1>", "<hypernet:…:1>" },
        { "<HYPERNET:velvet>", "<HYPERNET:…>" },
        { "<lora:a:0.5:lbw=1,0,1>", "<lora:…:0.5:lbw=1,0,1>" },
        { "<b>bold</b> and <embedding:x:1>", "<b>bold</b> and <embedding:x:1>" },
        { "a < b : c > d", "a < b : c > d" },
        { "no tag at all", "no tag at all" },
        { "<lora:abc", "<lora:abc" },
        { "<lora:abc then <lora:x:1>", "<lora:abc then <lora:…:1>" },
        { "", "" },
    };

    [Theory]
    [MemberData(nameof(Tags))]
    public void ATagLosesItsName_NothingElseChanges(string text, string shown) =>
        RecipeRows.WithoutTagNames(text).Should().Be(shown);

    [Fact]
    public void NoTag_ReturnsTheSameString()
    {
        const string text = "a cat on a roof at night";

        RecipeRows.WithoutTagNames(text).Should().BeSameAs(text);
    }

    [Theory]
    [InlineData("a <lora:x:1> b <c> d", "a <…> b <…> d")]
    [InlineData("<lora:abc", "<lora:abc")]
    [InlineData("a > b < c", "a > b < c")]
    [InlineData("plain", "plain")]
    public void TheFallback_HidesEveryAngleBracketRun(string text, string shown) =>
        RecipeRows.WithoutAnyTag(text).Should().Be(shown);
}
