using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>The user's own ways to write captions (#173).</summary>
public class CaptionPresetsTests
{
    private static readonly CaptionPreset Portraits = new("Portraits", "Describe the face.", 40, "hat");
    private static readonly IReadOnlyList<CaptionPreset> All = [Portraits, new("Knight", CaptionAsk.Default.Instruction, 200, "")];

    private static CaptionDialogSetting Of(CaptionPreset preset) => new(preset.Instruction, preset.MostWords, preset.LeaveOut) { Preset = preset.Name };

    [Theory]
    [InlineData("  ", "Give it a name.")]
    [InlineData("portraits ", "There is a preset of that name already. Choose another one.")]
    [InlineData("own instruction", "One of Studio's own has that name. Choose another one.")]
    [InlineData("CINEMATIC description", "One of Studio's own has that name. Choose another one.")]
    [InlineData("Made from these choices", "One of Studio's own has that name. Choose another one.")]
    [InlineData("another own instruction", "One of Studio's own has that name. Choose another one.")]
    [InlineData("Made from these choices, changed", "The list says “…, changed” itself when a text was changed. Choose another name.")]
    [InlineData("detailed description, changed", "The list says “…, changed” itself when a text was changed. Choose another name.")]
    [InlineData("Landscapes", null)]
    [InlineData("\u200B", "Give it a name.")]
    [InlineData("Port\u200Braits", "There is a preset of that name already. Choose another one.")]
    [InlineData("My \t preset", "There is a preset of that name already. Choose another one.")]
    [InlineData("Cafe\u0301", "There is a preset of that name already. Choose another one.")]
    [InlineData("\uD800", null)]
    [InlineData("👩‍🎨", null)]
    [InlineData("Portraits, changed", "The list says “…, changed” itself when a text was changed. Choose another name.")]
    [InlineData("Mine", "The list says “…, changed” itself when a text was changed. Choose another name.")]
    public void AName_IsThereOnce(string name, string? why) => CaptionPresets.WhyNotName(name, [.. All, new("My preset", "x", null, ""), new("Café", "x", null, ""), new("Mine, changed", "x", null, "")]).Should().Be(why);

    [Fact]
    public void ARenamedOne_MayKeepItsName_InAnotherCase()
    {
        CaptionPresets.WhyNotName("PORTRAITS", All, renamed: "Portraits").Should().BeNull();
        CaptionPresets.WhyNotName("knight", All, renamed: "Portraits").Should().NotBeNull();
        CaptionPresets.WhyNotName(new string('x', 61), All).Should().Be("A name has 60 characters at most.");
    }

    [Fact]
    public void ASetting_IsCalledByItsPreset_AndSaysThatItWasChanged()
    {
        CaptionPresets.NameOf(Of(Portraits), All).Should().Be("Portraits");
        CaptionPresets.NameOf(Of(Portraits) with { Instruction = "Describe the nose." }, All).Should().Be("Portraits, changed");
        CaptionPresets.NameOf(Of(Portraits) with { MostWords = null }, All).Should().Be("Portraits, changed");
        CaptionPresets.NameOf(Of(Portraits) with { LeaveOut = "" }, All).Should().Be("Portraits, changed");
        CaptionPresets.NameOf(Of(Portraits) with { Instruction = "Other." }, []).Should().Be(CaptionStyles.Own, "it was deleted");
    }

    // It was renamed after the dialog was left.
    [Fact]
    public void ASetting_FindsItsPreset_UnderAnotherName()
    {
        CaptionPresets.NameOf(Of(Portraits) with { Preset = "Faces" }, All).Should().Be("Portraits");
        CaptionPresets.NameOf(Of(All[1]) with { Preset = "Rider" }, All).Should().Be("Knight", "also one that was made from the choices");
        CaptionPresets.NameOf(CaptionDialogSetting.Default, All).Should().Be("Everything, whole sentences", "the choices make the same text, and nobody has picked the preset");
    }

    [Fact]
    public void WhatNobodyHasUnderAName_IsKept_WhenAnotherTakesItsPlace()
    {
        var changed = Of(Portraits) with { Instruction = "Describe the nose." };
        var next = CaptionDialogSetting.Default.After(changed, All);
        next.Should().Be(CaptionDialogSetting.Default with { Own = "Describe the nose.", OwnMostWords = 40, OwnLeaveOut = "hat", OwnPreset = "Portraits" });

        // What is there under its name needs no place.
        Of(Portraits).After(next, All).Own.Should().Be("Describe the nose.");
        CaptionDialogSetting.Default.After(Of(Portraits) with { Own = "older" }, All).Own.Should().Be("older");
        CaptionPresets.IsOwn(Of(Portraits) with { Instruction = " " }, All).Should().BeFalse();
    }

    // Nobody has written a text then, and his own one would be gone.
    [Fact]
    public void ADeletedPresetsText_OrAnotherNumber_DoesNotTakeThePlaceOfTheUsersOwn()
    {
        var mine = Of(Portraits) with { Own = "My long own text." };
        CaptionDialogSetting.Default.After(mine, []).Own.Should().Be("My long own text.", "the preset was deleted");
        CaptionDialogSetting.Default.After(mine with { MostWords = 50 }, All).Own.Should().Be("My long own text.");
        CaptionDialogSetting.Default.After(mine with { Own = null }, []).Own.Should().Be("Describe the face.", "there is no other to lose");
    }

    // #163: one letter too many in another text, and the user's own one was gone. Nor may a text he has changed on purpose be lost.
    [Fact]
    public void AChangedText_IsKeptBesideTheUsersOwn()
    {
        var mine = Of(Portraits) with { Own = "My long own text.", OwnMostWords = 33, OwnLeaveOut = "o" };
        var next = CaptionDialogSetting.Default.After(mine with { Instruction = "Describe the nose." }, All);
        (next.Own, next.OwnMostWords, next.OwnLeaveOut).Should().Be(("My long own text.", 33, "o"));
        next.Other.Should().Be(new KeptCaption("Describe the nose.", 40, "hat", "Portraits"));

        // It goes along, and the next one takes its place, never the user's own.
        Of(Portraits).After(next, All).Other.Should().Be(next.Other);
        next = Of(Portraits).After(next with { Instruction = "Describe the ear." }, All);
        (next.Own, next.Other).Should().Be(("My long own text.", new KeptCaption("Describe the ear.", 200, "", null)));
        Of(Portraits).After(next with { Instruction = "My long own text.", MostWords = 50, Preset = null }, All).Should().Match<CaptionDialogSetting>(s => s.OwnMostWords == 50 && s.Other == next.Other, "it is his own one");
        Of(Portraits).After(next with { Instruction = "Describe the ear.", MostWords = 50, Preset = null }, All).Other!.MostWords.Should().Be(50);

        // Nobody has written these.
        CaptionDialogSetting.Default.After(next with { Instruction = Portraits.Instruction, Preset = "Portraits" }, []).Other.Should().Be(next.Other, "the preset was deleted");
    }

    // What captions were written with is no slip: the next one costs the text before it, never this one.
    [Fact]
    public void WhatCaptionsWereWrittenWith_IsTheUsersOwn()
    {
        var setting = Of(Portraits) with { Instruction = "Describe the nose.", Own = "Mine.", OwnMostWords = 33, OwnLeaveOut = "o", Other = new KeptCaption("Describe the nose.", 40, "hat", "Portraits") };
        setting.WrittenWith(All).Should().Be(setting with { Own = "Describe the nose.", OwnMostWords = 40, OwnLeaveOut = "hat", OwnPreset = "Portraits", Other = new KeptCaption("Mine.", 33, "o", null) });
        (setting with { Preset = null, Other = setting.Other! with { From = "Detailed description" } }).WrittenWith(All).OwnPreset.Should().BeNull("that is none of his presets");

        var others = setting with { Instruction = "Mine." };
        others.WrittenWith(All).Should().Be(others);
        var nobodys = Of(Portraits) with { MostWords = 50, Own = "Mine.", Other = new KeptCaption(Portraits.Instruction, 50, "hat", "Portraits") };
        nobodys.WrittenWith(All).Should().Be(nobodys, "only the number is another one");
    }

    // Ticks and a number alone are kept as long as there is nothing else to keep: a text somebody writes takes their place, and does not stand behind them.
    [Fact]
    public void WhatNobodyHasWritten_GivesWay()
    {
        var number = Of(Portraits) with { MostWords = 50, Own = Portraits.Instruction, OwnMostWords = 50, OwnPreset = "Portraits" };
        var written = CaptionDialogSetting.Default.After(number with { Instruction = "I have written this.", Preset = null }, All);
        (written.Own, written.Other).Should().Be(("I have written this.", null));

        var ticked = Of(All[1]) with { Own = new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CharacterTraits.Hair).Instruction, OwnPreset = "Knight" };
        written = CaptionDialogSetting.Default.After(ticked with { Instruction = "I have written this.", Preset = null }, All);
        (written.Own, written.Other).Should().Be(("I have written this.", null));
    }

    [Theory]
    [InlineData("Portraits", "Portraits, changed")]
    [InlineData("PORTRAITS", "Portraits, changed")]
    [InlineData("Made from these choices", "Made from these choices, changed")]
    [InlineData("Detailed description", "Detailed description, changed")]
    [InlineData("Deleted", "Another own instruction")]
    [InlineData(null, "Another own instruction")]
    public void TheOtherText_IsCalledByWhatItWasMadeFrom(string? from, string name) => CaptionPresets.OtherNameOf(from, CaptionStyles.Own, All).Should().Be(name);

    [Fact]
    public void TheOtherText_NeverHasTheNameOfTheFirst() => CaptionPresets.OtherNameOf("Portraits", "Portraits, changed", All).Should().Be("Another own instruction");

    [Fact]
    public void TheOtherText_FollowsItsPresetToo()
    {
        var left = CaptionDialogSetting.Default with { Own = "Mine.", OwnLeaveOut = "", Other = new KeptCaption("Describe the nose.", 40, "hat", "portraits") };
        left.Follow(All, "Portraits", Portraits with { Name = "Faces" }, isRenamed: true).Other!.From.Should().Be("Faces");
        left.WithoutOwnPreset("Portraits").Other!.From.Should().BeNull();
        left.Forget([], Portraits with { Instruction = "Something else." }).Other!.From.Should().BeNull("another preset has the name now");
        left.Forget(All, Portraits).Should().Be(left);
    }

    // They belong to no preset, and come back when it is left: also at another opening.
    [Fact]
    public void TheGeneralWordsToLeaveOut_OutliveAPreset()
    {
        var general = new CaptionDialogSetting(CaptionAsk.Default.Instruction, 120, "text, watermark");
        var with = Of(Portraits).After(general, All);
        (with.LeaveOut, with.PlainLeaveOut, with.PlainMostWords).Should().Be(("hat", "text, watermark", 120));
        Of(All[1]).After(with, All).PlainLeaveOut.Should().Be("text, watermark");
        (general.After(with, All).PlainLeaveOut, general.After(with, All).LeaveOut).Should().Be((null, "text, watermark"));
    }

    // An older Studio did not save the words of the own text.
    [Fact]
    public void AnOlderOwnText_KeepsTheWordsItHad()
    {
        var old = new CaptionDialogSetting(CaptionAsk.Default.Instruction, 200, "text, watermark") { Own = "Mine." };
        Of(Portraits).After(old, All).OwnLeaveOut.Should().Be("text, watermark");
    }

    [Fact]
    public void WhatTheDialogWasLeftAt_FollowsItsPreset()
    {
        var (nose, faces) = (Portraits with { Instruction = "Describe the nose." }, Portraits with { Name = "Faces" });
        var left = Of(Portraits) with { Own = "x", OwnPreset = "portraits" };
        left.Follow(All, "Portraits", nose, isRenamed: false).Should().Be(Of(nose) with { Own = "x", OwnPreset = "Portraits" });
        (left with { Preset = null }).Follow(All, "Portraits", nose, isRenamed: false).Instruction.Should().Be("Describe the nose.");
        (left with { Instruction = "changed" }).Follow(All, "Portraits", faces, isRenamed: true).Should().Be(left with { Instruction = "changed", Preset = "Faces", OwnPreset = "Faces" });

        var other = Of(All[1]);
        other.Follow(All, "Portraits", nose, isRenamed: false).Should().Be(other);
    }

    // Whoever ticks a box has written nothing.
    [Fact]
    public void ATextTheChoicesMade_NeverTakesThePlaceOfAWrittenOne()
    {
        var knight = new CaptionPreset("Knight", new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction, 200, "");
        var ticked = new CaptionDialogSetting(new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CharacterTraits.Hair).Instruction, 200, "") { Preset = "Knight" };
        CaptionPresets.TakesOwnPlace(ticked, "My long own text.", [knight]).Should().BeFalse();
        CaptionPresets.TakesOwnPlace(ticked, null, [knight]).Should().BeTrue();
        CaptionPresets.TakesOwnPlace(ticked, CaptionAsk.Default.Instruction, [knight]).Should().BeTrue("that one was ticked as well");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(200, true)]
    [InlineData(200, false)]
    public void TheGeneralNumber_KnowsWhetherItWasTyped(int? words, bool isTyped)
    {
        var general = new CaptionDialogSetting("x", 1, "") { PlainLeaveOut = "text", PlainMostWords = words, PlainIsTyped = isTyped };
        CaptionPresets.PlainOf(Of(Portraits).After(general, All)).Should().Be((new WordLimit(words, isTyped), "text"));
    }

    // Deleted, and another one has its name now.
    [Fact]
    public void ANameThatOnlyADeletedPresetHad_IsForgotten()
    {
        var places = new CaptionPreset("Places", "Describe the place.", null, "");
        var left = Of(Portraits) with { PlainLeaveOut = "text", PlainMostWords = 120, Own = "Mine.", OwnPreset = "portraits" };
        var other = Portraits with { Instruction = "Something else." };
        var now = left.Forget([places], other);
        (now.Preset, now.OwnPreset, now.Instruction, now.LeaveOut).Should().Be(("", null, Portraits.Instruction, Portraits.LeaveOut));
        left.Forget(All, other).Should().Be(left, "it is there still");
        left.Forget([places], Portraits).Preset.Should().Be("Portraits", "it is the same one again");

        var made = left with { Instruction = CaptionAsk.Default.Instruction };
        now = made.Forget([places], other);
        (now.Preset, now.MostWords, now.LeaveOut, now.PlainLeaveOut).Should().Be((null, 120, "text", null));
        left.Follow([places], "Places", places with { Name = "Portraits" }, isRenamed: true).OwnPreset.Should().BeNull();
    }

    // A deleted preset's text is nobody's own, also when another preset has its name by now.
    [Fact]
    public void ANewPresetWithADeletedOnesName_DoesNotCostTheOwnText()
    {
        var left = Of(Portraits) with { PlainLeaveOut = "", PlainMostWords = 200, Own = "Mine." };
        var other = Portraits with { Instruction = "Something else." };
        Of(other).After(left, []).Own.Should().Be("Mine.", "a deleted one takes nobody's place");
        Of(other).After(left.Forget([], other), [other]).Own.Should().Be("Mine.");
    }
}
