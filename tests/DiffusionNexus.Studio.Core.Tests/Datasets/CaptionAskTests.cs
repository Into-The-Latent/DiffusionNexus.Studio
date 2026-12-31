using DiffusionNexus.Studio.Core.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>How the captions are to be, and what the engine is told for it (#161).</summary>
public sealed class CaptionAskTests
{
    private static IEnumerable<CaptionAsk> All() =>
        from subject in Enum.GetValues<CaptionSubject>()
        from form in Enum.GetValues<CaptionForm>()
        select new CaptionAsk(subject, form, CaptionAsk.UsuallyNamed);

    [Fact]
    public void Every_choice_has_its_own_instruction_that_fits_and_can_be_read_back()
    {
        All().Select(a => a.Instruction).Should().OnlyHaveUniqueItems().And.OnlyContain(i => i.Length <= CaptionText.MostInstruction);
        All().Should().OnlyContain(a => CaptionAsk.Of(a.Instruction) == a && CaptionAsk.Of(a.Instruction + " ") == a);
        All().Select(a => CaptionStyles.NameOf(a.Instruction)).Should().StartWith(["Everything, whole sentences", "Everything, tags", "Character, whole sentences"]);
        CaptionStyles.All.Should().OnlyContain(s => CaptionAsk.Of(s.Instruction) == null);
    }

    [Fact]
    public void Any_ticks_of_a_character_can_be_read_back()
    {
        for (var ticks = 0; ticks < 1 << CaptionAsk.Traits.Count; ticks++)
        {
            var ask = new CaptionAsk(CaptionSubject.Character, CaptionForm.Tags, (CharacterTraits)ticks);
            if (CaptionAsk.Of(ask.Instruction) != ask) CaptionAsk.Of(ask.Instruction).Should().Be(ask);
        }
    }

    [Fact]
    public void A_character_is_told_what_to_name_and_what_not()
    {
        var text = new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CharacterTraits.Hair | CharacterTraits.Clothing).Instruction;

        text.Should().Contain(" Describe only: hair, clothing. Do not mention: eyes, facial features, skin, body shape and age, accessories, facial expression, pose and action, ");
        CaptionAsk.UsuallyNamed.Should().NotHaveFlag(CharacterTraits.Hair).And.NotHaveFlag(CharacterTraits.Eyes).And.HaveFlag(CharacterTraits.Clothing);

        var all = CaptionAsk.Traits.Aggregate(CharacterTraits.None, (a, t) => a | t.Trait);
        new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, all).Instruction.Should().NotContain("Do not mention");
        new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CharacterTraits.None).Instruction.Should().NotContain("Describe only").And.Contain("Say only what kind of character it is");

        // It would bring the hair back in.
        text.Should().NotContain("what is visible");
    }

    [Fact]
    public void A_style_is_never_told_of() =>
        new CaptionAsk(CaptionSubject.Style, CaptionForm.Tags, default).Instruction.Should().Contain("Never mention the artistic style").And.Contain("separated by commas");

    [Fact]
    public void A_changed_text_is_nobodys_choice()
    {
        var text = CaptionAsk.Default.Instruction;

        CaptionAsk.Of(text + " In German.").Should().BeNull();
        CaptionAsk.Of("").Should().BeNull();
        CaptionAsk.Of("x Describe only: hair").Should().BeNull();
        CaptionStyles.NameOf(text.Replace("neutral", "poetic")).Should().Be(CaptionStyles.Own);
    }

    [Theory]
    [InlineData("Character", CaptionSubject.Character)]
    [InlineData(" styles ", CaptionSubject.Style)]
    [InlineData("concept", CaptionSubject.Concept)]
    [InlineData("Clothing", null)]
    [InlineData(null, null)]
    public void A_category_may_say_what_it_is(string? category, CaptionSubject? subject) => CaptionAsk.SubjectOf(category).Should().Be(subject);

    // What was saved with a text: only a number that is not the choices' own was somebody's wish. "No limit" was one there, and none beside another text.
    [Theory]
    [InlineData(true, 200, 50, null)]
    [InlineData(true, 120, 120, 120)]
    [InlineData(true, null, null, null)]
    [InlineData(false, null, 50, null)]
    [InlineData(false, 40, 40, 40)]
    // Studio's own numbers are nobody's wish: they stood there when somebody changed a word of the text (review round 2).
    [InlineData(false, 200, 50, null)]
    [InlineData(false, 50, 50, null)]
    public void Only_a_typed_limit_stays(bool isMade, int? saved, int? withTags, int? withAStyle)
    {
        var limit = WordLimit.Saved(isMade ? CaptionAsk.Default : null, saved);

        limit.Words.Should().Be(saved);
        limit.For(CaptionAsk.Default with { Form = CaptionForm.Tags }).Words.Should().Be(withTags);
        limit.For(null).Words.Should().Be(withAStyle);
        limit.For(null).For(CaptionAsk.Default).Words.Should().Be(limit.IsTyped ? saved : 200);
    }
}
