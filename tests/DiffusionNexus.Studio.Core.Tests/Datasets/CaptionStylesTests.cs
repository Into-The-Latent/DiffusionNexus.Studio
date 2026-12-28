using DiffusionNexus.Studio.Core.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

public sealed class CaptionStylesTests
{
    [Fact]
    public void All_are_the_old_apps_seven()
    {
        CaptionStyles.All.Select(s => s.Name).Should().Equal(
            "Uncensored captioning", "Tags (SD 1.5, SDXL, Pony, Illustrious)", "Simple description (modern models)", "Detailed description",
            "Ultra detailed description", "Cinematic description", "Detailed analysis");
        CaptionStyles.All.Should().OnlyContain(s => s.Instruction.Length > 100 && s.Instruction.Length <= CaptionText.MostInstruction);
        CaptionStyles.All.Select(s => s.Instruction).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void NameOf_a_changed_text_is_an_own_instruction()
    {
        var tags = CaptionStyles.All[1];

        CaptionStyles.NameOf(tags.Instruction).Should().Be(tags.Name);
        CaptionStyles.NameOf(tags.Instruction + " ").Should().Be(tags.Name, "a blank at the end changes nothing");
        CaptionStyles.NameOf(tags.Instruction + " In German.").Should().Be(CaptionStyles.Own);
        CaptionStyles.NameOf("").Should().Be(CaptionStyles.Own);
    }
}
