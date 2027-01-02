using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What the captions of a character leave out is what it always has (#215): one answer, asked in several places.</summary>
public class BelongingTests
{
    private static CaptionAsk Character(CharacterTraits named) => new(CaptionSubject.Character, CaptionForm.Sentences, named);

    [Fact]
    public void WhatTheCaptionsLeaveOut_BelongsToIt()
    {
        var (belongs, clothing) = Belonging.From(Character(CaptionAsk.UsuallyNamed));

        belongs!.Always.Should().Be(SetTraits.Hair | SetTraits.Eyes | SetTraits.Skin | SetTraits.Body);
        belongs.MayChange.Should().Be(SetTraits.Clothing | SetTraits.Accessories);
        clothing.Should().BeNull("its clothes may change, and whether they do is asked when all are the same");
    }

    [Fact]
    public void ClothesAndAccessories_ToldToBeLeftOut_BelongToIt()
    {
        var (belongs, clothing) = Belonging.From(Character(CharacterTraits.Hair | CharacterTraits.Pose));

        belongs!.Always.Should().Be(SetTraits.Eyes | SetTraits.Skin | SetTraits.Body | SetTraits.Accessories);
        clothing.Should().Be(new ClothingAnswer(true, ""));
    }

    [Theory]
    [InlineData(CaptionSubject.Everything)]
    [InlineData(CaptionSubject.Style)]
    [InlineData(CaptionSubject.Concept)]
    public void OfAnythingElse_NothingWasSaid(CaptionSubject subject) => Belonging.From(new CaptionAsk(subject, CaptionForm.Tags, CharacterTraits.None)).Should().Be(((Belonging?)null, (ClothingAnswer?)null));

    [Fact]
    public void TheAnswerOfTheCheck_IsThatOfTheCaptions()
    {
        var settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Hair | SetTraits.Accessories, MayChange: SetTraits.Eyes | SetTraits.Skin | SetTraits.Body), Clothing = new ClothingAnswer(true, "red_jacket") };

        var ask = Belonging.Into(settings, Character(CaptionAsk.UsuallyNamed | CharacterTraits.Face));

        ask.Named.Should().Be(CharacterTraits.Eyes | CharacterTraits.Skin | CharacterTraits.Body | CharacterTraits.Face | CharacterTraits.Expression | CharacterTraits.Pose | CharacterTraits.Background
            | CharacterTraits.Lighting | CharacterTraits.Camera);
        Belonging.Into(CheckSettings.Default, ask).Should().Be(ask, "nobody has said anything");
        var style = new CaptionAsk(CaptionSubject.Style, CaptionForm.Tags, CaptionAsk.UsuallyNamed);
        Belonging.Into(settings, style).Should().Be(style);
    }

    [Fact]
    public void ThereAndBack_IsTheSame()
    {
        foreach (var named in new[] { CharacterTraits.None, CaptionAsk.UsuallyNamed, CharacterTraits.Hair | CharacterTraits.Clothing, CharacterTraits.Eyes | CharacterTraits.Accessories })
        {
            var (belongs, clothing) = Belonging.From(Character(named));
            Belonging.Into(CheckSettings.Default with { Belongs = belongs, Clothing = clothing }, Character(named)).Named.Should().Be(named);
        }
    }

    [Fact]
    public void ItIsKeptWithTheVersion()
    {
        var folder = Directory.CreateTempSubdirectory("belongs").FullName;
        try
        {
            var settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Hair | SetTraits.Body, MayChange: SetTraits.Eyes | SetTraits.Clothing), Clothing = new ClothingAnswer(true, "") };
            CheckFile.Change(folder, r => r with { Settings = settings });
            CheckFile.Read(folder).Record.Settings.Should().Be(settings);

            CheckFile.Change(folder, r => r with { Settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Concept, SetTraits.Thing, "paper_lantern") } });
            CheckFile.Read(folder).Record.Settings.Should().Be(CheckSettings.Default with { Belongs = new Belonging(LoraKind.Concept, SetTraits.Thing, "paper_lantern") });

            CheckFile.Change(folder, r => r with { Settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.None) } });
            CheckFile.Read(folder).Record.Settings.Belongs.Should().Be(new Belonging(LoraKind.Character, SetTraits.None), "that nothing belongs to it is an answer too");

            // As the version before wrote it.
            File.WriteAllText(Path.Combine(folder, CheckFile.FileName), """{"version":1,"settings":{"model":"Newer","belongs":{"clothing":true,"outfit":"armor"}}}""");
            CheckFile.Read(folder).Record.Settings.Should().Be(CheckSettings.Default with { Clothing = new ClothingAnswer(true, "armor") });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ---------- what the caption windows say ----------

    [Fact]
    public void WhatTheCaptionsLeaveOut_IsTheAnswer_AndTheClothesKeepTheirName()
    {
        var ask = CaptionAsk.Default with { Subject = CaptionSubject.Character, Named = CharacterTraits.Hair };
        var red = new ClothingAnswer(true, "red_jacket");
        var before = CheckSettings.Default with { Trigger = "mo", Clothing = red, Belongs = new Belonging(LoraKind.Character, SetTraits.Hair) };

        var after = Belonging.Answer(before, ask);

        after.Should().Be(before with { Belongs = new Belonging(LoraKind.Character, SetTraits.Eyes | SetTraits.Skin | SetTraits.Body | SetTraits.Accessories, MayChange: SetTraits.Hair) });
        Belonging.Answer(after, ask).Should().Be(after, "nothing new was said");
        Belonging.Answer(before, ask with { Subject = CaptionSubject.Style }).Should().BeSameAs(before);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, false)]
    [InlineData(null, null)]
    public void ClothesTheCaptionsName_BelongToNobody(bool? before, bool? after)
    {
        var ask = CaptionAsk.Default with { Subject = CaptionSubject.Character, Named = CharacterTraits.Clothing };
        var settings = CheckSettings.Default with { Clothing = before is { } said ? new ClothingAnswer(said, "red_jacket") : null };

        (Belonging.Answer(settings, ask).Clothing?.Belongs).Should().Be(after);
    }

    // ---------- what the first review found ----------

    // One tick in the check says nothing of the boxes beside it.
    [Fact]
    public void WhatNobodyHasSaidAnythingOf_StaysAsItUsuallyIs()
    {
        var settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Hair) };

        Belonging.Into(settings, Character(CaptionAsk.UsuallyNamed)).Named.Should().Be(CaptionAsk.UsuallyNamed);
    }

    [Fact]
    public void ClothesThatAreNamed_StayNamed_WhateverWasLeftLast()
    {
        var settings = Belonging.Answer(CheckSettings.Default, Character(CaptionAsk.UsuallyNamed));

        Belonging.Into(settings, Character(CharacterTraits.Pose)).Named.Should().HaveFlag(CharacterTraits.Clothing);
    }

    // The next dataset's character is another one.
    [Fact]
    public void WhatAVersionHasAnAnswerFor_IsNotKeptForTheNextOne()
    {
        var settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Accessories, MayChange: SetTraits.Eyes), Clothing = new ClothingAnswer(true, "") };
        var here = Belonging.Into(settings, Character(CaptionAsk.UsuallyNamed)) with { Form = CaptionForm.Tags };
        here = here with { Named = here.Named | CharacterTraits.Face };

        Belonging.General(settings, here, Character(CaptionAsk.UsuallyNamed)).Should().Be(new CaptionAsk(CaptionSubject.Character, CaptionForm.Tags, CaptionAsk.UsuallyNamed | CharacterTraits.Face));
        Belonging.General(settings, here, new CaptionAsk(CaptionSubject.Style, CaptionForm.Tags, CharacterTraits.None)).Named.Should().Be(CaptionAsk.UsuallyNamed | CharacterTraits.Face, "of a style nothing was ticked");
        Belonging.General(CheckSettings.Default, here, Character(CaptionAsk.UsuallyNamed)).Should().Be(here, "nobody has said anything of this version");
    }
}
