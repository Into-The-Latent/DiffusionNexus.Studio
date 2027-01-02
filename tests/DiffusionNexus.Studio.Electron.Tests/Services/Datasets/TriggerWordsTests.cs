using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>What Studio says about trigger words (#201): what was tested, and what is only usual.</summary>
public class TriggerWordsTests
{
    [Theory]
    [InlineData("", "Do I need one?", false)]
    [InlineData("Lena Varo", "Do I need one?", false)]
    [InlineData("woman", "An everyday word", true)]
    [InlineData("xq7zk9w", "A random string", true)]
    public void TheLink_SaysWhatSpeaksAgainstTheWord(string word, string text, bool isDoubt) => TriggerWords.Link(word).Should().Be((text, isDoubt));

    [Fact]
    public void EveryDoubt_HasItsReason()
    {
        TriggerWords.Advice(TriggerChoice.Name, " woman ").Should().Be("“woman” is a word the model knows already. Everything it draws as that could change. Add something to it.");
        TriggerWords.Advice(TriggerChoice.Word, "xq7zk9w").Should().Be("A random string is torn into pieces by the model and works no better than an everyday word.");
        TriggerWords.Advice(TriggerChoice.Word, "lenavaro").Should().Be("Studio knows nothing against it.");
        TriggerWords.Advice(TriggerChoice.Name, "").Should().Be("For example “Lena Varo”.");
        TriggerWords.Advice(TriggerChoice.Word, "").Should().Be("For example “lenavaro”.");
        TriggerWords.Advice(TriggerChoice.Name, "", LoraKind.Style).Should().Be("For example “Varo ink style”.");
        TriggerWords.Advice(TriggerChoice.Word, "", LoraKind.Concept).Should().Be("For example “varolantern”.");
        TriggerWords.Advice(TriggerChoice.None, "woman").Should().Be("The LoRA works as soon as it is loaded.");
    }

    [Theory]
    [InlineData(null, "Not advised for a character: everybody in the picture may look like them.")]
    [InlineData(LoraKind.Character, "Not advised for a character: everybody in the picture may look like them.")]
    [InlineData(LoraKind.Style, "You cannot switch it off in the prompt.")]
    [InlineData(LoraKind.Concept, "It may turn up in pictures that do not ask for it.")]
    public void WhatSpeaksAgainstNone_DependsOnWhatItLearns(LoraKind? kind, string against) => TriggerWords.Options(kind).Single(o => o.Choice == TriggerChoice.None).Against.Should().Be(against);

    [Fact]
    public void EachChoice_HasOneSentenceForAndOneAgainst()
    {
        foreach (var kind in Enum.GetValues<LoraKind>())
        {
            TriggerWords.Options(kind).Select(o => o.Choice).Should().Equal(TriggerChoice.Name, TriggerChoice.Word, TriggerChoice.None);
            TriggerWords.Options(kind).Should().OnlyContain(o => o.Name.Length > 0 && o.For.EndsWith('.') && o.Against.EndsWith('.'));
        }
    }

    // What the word is now decides which choice is open at the beginning.
    [Theory]
    [InlineData("", LoraKind.Style, TriggerChoice.None)]
    [InlineData("", LoraKind.Character, TriggerChoice.Name)]
    [InlineData("Lena Varo", LoraKind.Style, TriggerChoice.Name)]
    [InlineData("ohwx", LoraKind.Character, TriggerChoice.Word)]
    [InlineData("Lena", LoraKind.Character, TriggerChoice.Name)]
    [InlineData("woman", LoraKind.Character, TriggerChoice.Name)]
    public void TheWindowOpens_WithWhatFits(string word, LoraKind kind, TriggerChoice choice) => TriggerWords.ChoiceOf(word, kind).Should().Be(choice);

    // It is not known, so nobody may be told that it is.
    [Fact]
    public void WhatIsNotKnown_IsSaid() => TriggerWords.WhatIsKnown.Should().Contain("nobody seems to have compared").And.Contain("older models");
}
