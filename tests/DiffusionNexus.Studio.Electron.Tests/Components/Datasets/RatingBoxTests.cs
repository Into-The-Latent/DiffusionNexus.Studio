using System.IO;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>The rating on the step Check (#200) and what repeats in the pictures (#199), on the page.</summary>
public class RatingBoxTests : DatasetPagesContext
{
    private const int Count = 21;

    private readonly ManualClock _clock = new(DateTimeOffset.UtcNow);

    protected override TimeProvider Clock => _clock;

    public RatingBoxTests()
    {
        for (var i = 0; i < Count; i++)
        {
            Fixture.Picture($@"Robot\V1\{i:00}.png");
            Fixture.Write($@"Robot\V1\{i:00}.txt", $"sks, robot number {i}");
        }
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    private static readonly string[] Alike = ["1girl", "upper_body", "looking_at_viewer", "indoors", "red_jacket", "standing"];

    /// <summary>It was checked, and this is what the tagger has seen in picture i. Null: nobody asked it.</summary>
    private void WasChecked(Func<int, string[]>? seen, bool? belongs = null)
    {
        var pictures = Fixture.Content("Robot", 1).Items.Select(i => i.Media).ToList();
        var measures = pictures.ToDictionary(p => p.Name, p => new PictureMeasure(p.Length, p.LastWriteUtc, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false), StringComparer.OrdinalIgnoreCase);
        CheckFile.Change(Folder, _ => CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "sks", Clothing = belongs is { } said ? new ClothingAnswer(said, "red_jacket") : null }, Pictures = measures, IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, null, 0, 0, 0)]
        });
        if (seen is null) return;

        string[] words = [.. Enumerable.Range(0, pictures.Count).SelectMany(seen).Distinct()];
        for (var i = 0; i < pictures.Count; i++) Scores.Save(pictures[i], words, [.. words.Select(w => (Half)(seen(i).Contains(w) ? 0.9 : 0.01))]);
    }

    private IRenderedComponent<IComponent> Page(string step = "check")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"datasets/Robot?v=1&step={step}");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".ck-rate, .train").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
    }

    private static string Text(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private void Press(IRenderedComponent<IComponent> cut, string css, string text, double after = 1)
    {
        _clock.Advance(TimeSpan.FromSeconds(after));
        Do(cut, () => cut.FindAll(css).Single(b => Text(b) == text).Click());
    }

    private static IElement Axis(IRenderedComponent<IComponent> cut, string name) => cut.FindAll(".ck-ax").Single(a => Text(a.Children[0]) == name);

    private static string Chosen(IRenderedComponent<IComponent> cut) => Text(cut.Find(".ck-parts nav [aria-pressed=true] strong"));

    private static int Strip(IRenderedComponent<IComponent> cut) => cut.FindAll(".ck-strip button").Count;

    [Fact]
    public void TheWord_AndWhatHoldsItBack_AndWhatHelps()
    {
        WasChecked(_ => Alike, belongs: false);
        var cut = Page();

        Text(cut.Find(".ck-word")).Should().Be("Weak");
        cut.FindAll(".ck-rate .ck-pips i.f").Should().HaveCount(1);
        cut.FindAll(".ck-why p").Select(Text).Should().StartWith(["Held back by: variety. 21 of 21 show the upper body, 21 of 21 wear the same: red jacket.", "Bring some from nearer and from further away."]);
        cut.Markup.Should().NotContain("ck-number");
    }

    [Fact]
    public void TheFiveParts_AreThere_AndTheOneThatHoldsItBackIsOpen()
    {
        WasChecked(_ => Alike);
        var cut = Page();

        cut.FindAll(".ck-parts nav strong").Select(Text).Should().Equal("Amount", "Variety", "Belongs together", "Captions", "Picture quality");
        cut.FindAll(".ck-parts nav em").Select(Text).Should().Equal("Strong", "Weak", "Not checked", "Good", "Strong");
        Chosen(cut).Should().Be("Variety");

        Press(cut, ".ck-parts nav strong", "Picture quality");
        Chosen(cut).Should().Be("Picture quality");
        cut.FindAll(".ck-facts li").Select(Text).Should().Equal("No picture is blurred, badly damaged, empty or too small.", "No picture is there twice.");
    }

    [Fact]
    public void APartOfABar_ShowsItsPictures()
    {
        WasChecked(i => i < 4 ? ["1girl", "portrait"] : i == 4 ? ["1girl"] : ["1girl", "upper_body"]);
        var cut = Page();
        Axis(cut, "How close").QuerySelectorAll(".ck-bar button").Select(Text).Should().Equal("Upper body 16", "Face 4", "Not known 1");
        Strip(cut).Should().Be(Count);

        Press(cut, ".ck-bar button", "Face 4");
        Strip(cut).Should().Be(4);
        Text(cut.Find(".ck-shown")).Should().Be("Face: 4 of 21. Show all");

        // The second click of a double-click does not take it back.
        Press(cut, ".ck-bar button", "Face 4", after: 0.1);
        Strip(cut).Should().Be(4);

        // The same one again, or "Show all".
        Press(cut, ".ck-bar button", "Face 4");
        Strip(cut).Should().Be(Count);
        Press(cut, ".ck-bar button", "Not known 1");
        Press(cut, ".ck-shown button", "Show all");
        Strip(cut).Should().Be(Count);

        Do(cut, () => cut.FindAll(".ck-strip button")[3].Click());
        Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost>().Session!.Current!.Key.Should().Be("03.png");
    }

    [Fact]
    public void ManyOutfits_AreNotManyButtons()
    {
        string[] clothes = ["armor", "dress", "kimono", "hoodie", "sweater", "suit", "bodysuit", "cape", "robe"];
        WasChecked(i => ["1girl", clothes[i % 9]]);
        var cut = Page();

        var bar = Axis(cut, "Outfit").QuerySelectorAll(".ck-bar button").Select(Text).ToList();
        bar.Should().HaveCount(6);
        bar[^1].Should().Be("Others 8");
        Press(cut, ".ck-bar button", "Others 8");
        Strip(cut).Should().Be(8);
    }

    [Fact]
    public void WhetherTheClothesBelongToIt_IsAsked_Kept_AndCanBeTakenBack()
    {
        WasChecked(_ => Alike);
        var cut = Page();
        Text(Axis(cut, "Outfit").Children[2]).Should().Be("Belongs to it? Yes No");

        Press(cut, ".ck-ax button", "Yes");
        Text(Axis(cut, "Outfit").Children[2]).Should().Be("Belongs to the character Change");
        cut.WaitForAssertion(() => CheckFile.Read(Folder).Record.Settings.Clothing.Should().Be(new ClothingAnswer(true, "red_jacket")), PatientWaits.Guard);

        // The second click of a double-click is no other answer.
        Press(cut, ".ck-ax button", "Change", after: 0.1);
        Text(Axis(cut, "Outfit").Children[2]).Should().Be("Belongs to the character Change");
        Press(cut, ".ck-ax button", "Change");
        Press(cut, ".ck-ax button", "No");
        Text(Axis(cut, "Outfit").Children[2]).Should().Be("Nearly always: red jacket Change");
        cut.WaitForAssertion(() => CheckFile.Read(Folder).Record.Settings.Clothing.Should().Be(new ClothingAnswer(false, "red_jacket")), PatientWaits.Guard);
    }

    // Up to 60 of them stood between the keyboard and the findings. In the viewer the arrows go through them.
    [Fact]
    public void TheStrip_IsOneStopForTheKeyboard()
    {
        WasChecked(_ => Alike);

        var tabs = Page().FindAll(".ck-strip button").Select(b => b.GetAttribute("tabindex")).ToList();

        tabs.Should().HaveCountGreaterThan(5);
        tabs[0].Should().NotBe("-1");
        tabs.Skip(1).Should().OnlyContain(t => t == "-1");
    }

    [Fact]
    public void WhatRepeats_HasAFilterOfItsOwn()
    {
        WasChecked(_ => Alike);
        var cut = Page();

        Press(cut, ".ck-filters button", "Variety 1");
        Text(cut.Find(".ck-row .ck-finding b")).Should().Be("21 of 21 pictures show the upper body");
    }

    [Fact]
    public void HowItIsWorkedOut_IsSaid()
    {
        WasChecked(_ => Alike);
        var cut = Page();

        Press(cut, ".ck-why button", "How is this worked out?");
        cut.FindAll("[role=dialog] .ck-how dt").Select(Text).Should().Equal("Amount", "Variety", "Belongs together", "Captions", "Picture quality");
        Text(cut.Find("[role=dialog]")).Should().Contain("The weakest of the five parts is the rating.").And.Contain("It rates the dataset, not the LoRA");
        Press(cut, "[role=dialog] button", "Close");
        cut.FindAll("[role=dialog]").Should().BeEmpty();
    }

    [Fact]
    public void NeverChecked_HasTheSameBoxes()
    {
        var cut = Page();

        Text(cut.Find(".ck-word")).Should().Be("Not checked yet");
        cut.FindAll(".ck-parts nav button[disabled]").Should().HaveCount(5);
        cut.FindAll(".ck-now, .ck-parts").Should().HaveCount(2, "so nothing moves when it is checked");
    }

    [Fact]
    public void WithoutTheTagger_WhatIsWrongIsSaidAllTheSame_AndThereIsAWayToTheRest()
    {
        for (var i = 0; i < Count; i++) Fixture.Write($@"Robot\V1\{i:00}.txt", "");
        WasChecked(null);
        var cut = Page();

        // Without captions it is Weak, whatever repeats.
        Text(cut.Find(".ck-word")).Should().Be("Weak");
        Text(cut.Find(".ck-left li")).Should().Be("Nobody has looked at what repeats in the pictures. Look at them…");
    }

    [Theory]
    [InlineData(true, "Weak", "Held back by: variety. 21 of 21 show the upper body. Bring some from nearer and from further away.")]
    [InlineData(false, "Not checked yet", "Nobody has looked at this dataset yet.")]
    public void TheTrainStep_SaysTheSame_AndStopsNobody(bool wasChecked, string word, string text)
    {
        if (wasChecked) WasChecked(_ => Alike);
        var cut = Page("train");

        cut.WaitForAssertion(() => Text(cut.Find(".train-check .ck-word")).Should().Be(word), PatientWaits.Guard);
        string.Join(' ', cut.FindAll(".train-check .train-why p").Select(Text)).Should().Be(text);
        Text(cut.Find(".train")).Should().Contain("The rating never stops you from training.");
        cut.Find(".train button.primary").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void EachBar_HasAName()
    {
        WasChecked(_ => Alike);
        var cut = Page();

        cut.FindAll(".ck-ax[role=group]").Select(a => a.GetAttribute("aria-label")).Should().Equal("How close", "From where", "Background", "Outfit", "Pose", "Expression", "Light");
    }

    // The button that had the focus goes with its own click.
    [Fact]
    public void AfterAnAnswer_TheKeysStillReachTheBox()
    {
        WasChecked(_ => Alike);
        var cut = Page();
        int Given() => JSInterop.Invocations.Count(i => i.Identifier == "dnShell.focusIfNone");
        var before = Given();

        Press(cut, ".ck-ax button", "Yes");
        cut.WaitForAssertion(() => Given().Should().Be(before + 1), PatientWaits.Guard);
        Press(cut, ".ck-bar button", "Upper body 21");
        Press(cut, ".ck-shown button", "Show all");
        cut.WaitForAssertion(() => Given().Should().Be(before + 2), PatientWaits.Guard);
    }
}
