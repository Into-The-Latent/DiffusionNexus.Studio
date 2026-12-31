using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Running;

/// <summary>Does this caption belong to this picture? What a model answers is only an opinion when it can be read (part 4 of the dataset check).</summary>
public sealed class CaptionQuestionTests
{
    private const string Caption = "mychar, a woman with Red hair sitting on a beach";

    [Fact]
    public void The_question_holds_the_caption_and_says_what_the_trigger_word_is()
    {
        CaptionQuestion.Of(Caption, "mychar").Should().Contain($"\n{Caption}\n").And.Contain("\"mychar\" is only a name");
        CaptionQuestion.Of(Caption, "").Should().Contain(Caption).And.NotContain("only a name");
    }

    [Theory]
    [InlineData("""{"fits": true, "wrong": []}""", true)]
    [InlineData("""{"fits": false, "wrong": ["red hair", "beach"]}""", false, "red hair", "beach")]
    [InlineData("```json\n{\"fits\": false, \"wrong\": [\"red hair\"]}\n```", false, "red hair")]
    [InlineData("Here is my answer: {\"wrong\": [\"beach\"], \"fits\": true} I hope it helps.", true, "beach")]
    [InlineData("""{"fits": false}""", false)]
    [InlineData("""{"Fits": "true", "wrong": "beach"}""", true, "beach")]
    [InlineData("""{"fits": true, "wrong": null}""", true)]
    // Words nobody wrote, the same ones twice, and what is no text.
    [InlineData("""{"fits": false, "wrong": ["blue car", "Beach", "beach", "", 5, null]}""", false, "Beach")]
    public void An_answer_that_can_be_read_is_an_opinion(string answer, bool fits, params string[] wrong)
    {
        var opinion = CaptionQuestion.Read(answer, Caption);

        opinion!.Fits.Should().Be(fits);
        opinion.Wrong.Should().Equal(wrong);
    }

    [Theory]
    [InlineData(null), InlineData(""), InlineData("Yes, it fits."), InlineData("{"), InlineData("}{"), InlineData("{\"fits\": maybe}")]
    [InlineData("""{"wrong": ["beach"]}"""), InlineData("""{"fits": 1}"""), InlineData("""["fits"]"""), InlineData("""{"fits": "perhaps"}""")]
    public void Any_other_answer_is_none(string? answer) => CaptionQuestion.Read(answer, Caption).Should().BeNull();
}
