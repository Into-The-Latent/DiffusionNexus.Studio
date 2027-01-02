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
    [InlineData("Landscapes", null)]
    public void AName_IsThereOnce(string name, string? why) => CaptionPresets.WhyNotName(name, All).Should().Be(why);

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
}
