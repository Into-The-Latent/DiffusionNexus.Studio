using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What can be said about a caption without its picture (#139).</summary>
public class CaptionRulesTests
{
    [Theory]
    [InlineData("mychar, a woman", 1)]
    [InlineData("MyChar's hair is red", 1)]
    [InlineData("a photo of mychar.", 1)]
    [InlineData("mychar, mychar smiles", 2)]
    [InlineData("mycharacter, a woman", 0)]
    [InlineData("mychar_v2, a woman", 0)]
    [InlineData("a woman", 0)]
    public void ATrigger_IsAWholeWord_InAnyCase(string caption, int times) => CaptionRules.Count(caption, "mychar").Should().Be(times);

    [Fact]
    public void ATriggerOfSigns_IsFoundToo() => CaptionRules.Count("char (blue), a woman", "char (blue)").Should().Be(1);

    // Seen in real sets: a full stop behind the word, or a colon.
    [Theory]
    [InlineData("m@ch4r. The image is a photo. She smiles.", "m@ch4r")]
    [InlineData("mychar: a woman in a park", "mychar")]
    [InlineData("mychar.", "mychar")]
    [InlineData("mychar.v2 a woman", null)]
    [InlineData("a woman. She smiles.", null)]
    public void ATrigger_MayEndWithAnotherSign(string caption, string? trigger) =>
        CaptionRules.ProposedTrigger([caption, caption]).Should().Be(trigger);

    [Fact]
    public void AWordHalfOfTheCaptionsBeginWith_IsProposed()
    {
        CaptionRules.ProposedTrigger(["mychar, a woman", "Mychar, a man", "a dog", "a cat"]).Should().Be("mychar");
        CaptionRules.ProposedTrigger(["mychar, a woman", "a man", "a dog", ""]).Should().BeNull();
        CaptionRules.ProposedTrigger(["mychar, a woman"]).Should().BeNull();
        CaptionRules.ProposedTrigger(["a woman in red", "a man in red"]).Should().BeNull();
        CaptionRules.ProposedTrigger([]).Should().BeNull();

        // The engine is told to call a character that (#161): a training would begin with it as the trigger word.
        CaptionRules.ProposedTrigger(["woman, red coat, street", "woman, blue hat, beach"]).Should().BeNull();
    }

    [Theory]
    [InlineData("I'm sorry, I can't help with that.")]
    [InlineData("mychar, I’m sorry, but I can’t describe this image.")]
    [InlineData("I cannot assist with this request.")]
    [InlineData("I am unable to provide a description.")]
    [InlineData("As an AI language model, I do not see pictures.")]
    public void TheModelsRefusal_IsKnown(string caption) => CaptionRules.IsRefusal(caption, "mychar").Should().BeTrue();

    [Theory]
    [InlineData("mychar, a woman with a sign that says \"I'm sorry, I can't help\"")]
    [InlineData("a sorry looking dog")]
    [InlineData("I love you, written on a wall")]
    [InlineData("")]
    public void OtherTexts_AreNoRefusal(string caption) => CaptionRules.IsRefusal(caption, "mychar").Should().BeFalse();

    [Theory]
    [InlineData("The image shows a woman.", true)]
    [InlineData("mychar, this picture depicts a woman.", true)]
    [InlineData("mychar. The image is a photo of a woman.", true)]
    [InlineData("Here is a caption for the picture: a woman", true)]
    [InlineData("In this photo, a woman smiles.", true)]
    [InlineData("A woman looks at a picture. The image shows a dog.", false)]
    [InlineData("the woman shows her hand", false)]
    public void WordsAboutThePictureItself_AreKnown(string caption, bool is_) => CaptionRules.IsBoilerplate(caption, "mychar").Should().Be(is_);

    [Theory]
    [InlineData("mychar, 1girl, red hair, looking at viewer, smile", CaptionStyle.Tags)]
    [InlineData("A woman with red hair stands on a beach, and she looks at the sea.", CaptionStyle.Sentences)]
    [InlineData("mychar, a young woman with red hair sits in a chair", CaptionStyle.Sentences)]
    [InlineData("mychar", CaptionStyle.Unknown)]
    [InlineData("mychar, red dress", CaptionStyle.Unknown)]
    [InlineData("", CaptionStyle.Unknown)]
    public void TagsAndSentences_AreToldApart(string caption, CaptionStyle style) => CaptionRules.StyleOf(caption).Should().Be(style);
}
