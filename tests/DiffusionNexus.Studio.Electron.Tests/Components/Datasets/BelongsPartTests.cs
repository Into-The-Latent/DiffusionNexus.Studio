using System.IO;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Belongs together" on the step Check (#215): what has to be the same in all pictures, with its boxes, and the one that differs.</summary>
public class BelongsPartTests : DatasetPagesContext
{
    private const int Count = 26;

    private readonly ManualClock _clock = new(DateTimeOffset.UtcNow);

    protected override TimeProvider Clock => _clock;

    public BelongsPartTests()
    {
        for (var i = 0; i < Count; i++)
        {
            Fixture.Picture($@"Mo\V1\{i:00}.png");
            Fixture.Write($@"Mo\V1\{i:00}.txt", $"mo, number {i}");
        }
    }

    private string Folder => Fixture.PathOf("Mo", "V1");

    private CheckSettings Kept => CheckFile.Read(Folder).Record.Settings;

    private static string[] Mo(int i) => ["1girl", "brown_hair", i == 7 ? "green_eyes" : "blue_eyes", new[] { "upper_body", "portrait" }[i % 2], "red_jacket", new[] { "indoors", "outdoors" }[i % 2]];

    private void Lay(Func<int, string[]> seen, Belonging? belongs = null, LoraKind? kind = null, ClothingAnswer? clothing = null)
    {
        var pictures = Fixture.Content("Mo", 1).Items.Select(i => i.Media).ToList();
        CheckFile.Change(Folder, _ => CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Kind = kind, Trigger = "mo", Belongs = belongs, Clothing = clothing }, IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, null, 0, 0, 0)],
            Pictures = pictures.ToDictionary(p => p.Name, p => new PictureMeasure(p.Length, p.LastWriteUtc, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false), StringComparer.OrdinalIgnoreCase)
        });
        string[] words = [.. Enumerable.Range(0, Count).SelectMany(seen).Distinct()];
        for (var i = 0; i < Count; i++) Scores.Save(pictures[i], words, [.. words.Select(w => (Half)(seen(i).Contains(w) ? 0.9 : 0.01))]);
    }

    private IRenderedComponent<IComponent> Page(Func<int, string[]> seen, Belonging? belongs = null, LoraKind? kind = null, ClothingAnswer? clothing = null)
    {
        Lay(seen, belongs, kind, clothing);
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Mo?v=1&step=check");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".ck-rate").Should().NotBeEmpty(), PatientWaits.Guard);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => cut.FindAll(".ck-parts nav button").Single(b => Text(b.QuerySelector("strong")!) == "Belongs together").Click());
        return cut;
    }

    private static string Text(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IElement Trait(IRenderedComponent<IComponent> cut, string name) => cut.FindAll(".ck-ax").Single(a => Text(a.Children[0]) == name);

    private static string Says(IRenderedComponent<IComponent> cut, string name) => Text(Trait(cut, name).Children[2]);

    private static bool IsTicked(IRenderedComponent<IComponent> cut, string name) => Trait(cut, name).QuerySelector("input")!.HasAttribute("checked");

    private static void Tick(IRenderedComponent<IComponent> cut, string name, bool isTicked = true) => Do(cut, () => Trait(cut, name).QuerySelector("input")!.Change(isTicked));

    private static IReadOnlyList<string> Rows(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".ck-row .ck-finding").Select(Text)];

    [Fact]
    public void Ticked_ThePictureThatDiffers_IsNamed_AndTheAnswerIsKept()
    {
        var cut = Page(Mo);
        Text(cut.Find(".ck-from")).Should().Be("Tick what always belongs to the character, and Studio looks for the picture that differs.");
        cut.FindAll(".ck-ax > label").Select(Text).Should().Equal("Hair", "Eyes", "Skin", "Body", "Clothing", "Accessories");
        Says(cut, "Eyes").Should().Be("Not said yet");
        Rows(cut).Should().NotContain(r => r.Contains("Eyes:"));

        Tick(cut, "Eyes");
        Tick(cut, "Hair");

        (IsTicked(cut, "Eyes"), IsTicked(cut, "Hair"), IsTicked(cut, "Skin")).Should().Be((true, true, false));
        (Says(cut, "Eyes"), Says(cut, "Hair")).Should().Be(("1 differs: green", "The same in all"));
        Rows(cut).Should().ContainSingle(r => r.Contains("Eyes: green here, blue in 25 of 26"));
        Text(cut.Find(".ck-word")).Should().Be("Fair");
        cut.WaitForAssertion(() => Kept.Belongs.Should().Be(new Belonging(LoraKind.Character, SetTraits.Eyes | SetTraits.Hair)), PatientWaits.Guard);

        Tick(cut, "Eyes", isTicked: false);
        Says(cut, "Eyes").Should().Be("May change");
        cut.WaitForAssertion(() => Kept.Belongs.Should().Be(new Belonging(LoraKind.Character, SetTraits.Hair, MayChange: SetTraits.Eyes)), PatientWaits.Guard);
    }

    [Fact]
    public void APartOfABar_ShowsItsPictures()
    {
        var cut = Page(Mo, new Belonging(LoraKind.Character, SetTraits.Eyes));

        Do(cut, () => Trait(cut, "Eyes").QuerySelectorAll("button").Single(b => Text(b) == "Green 1").Click());

        cut.FindAll(".ck-strip button").Should().ContainSingle().Which.GetAttribute("title").Should().Be("07.png");
        Text(cut.Find(".ck-shown")).Should().Be("Green: 1 of 26. Show all");

        // Nobody sees that bar any more, so it shows nothing of it.
        Do(cut, () => cut.FindAll(".ck-parts nav button").Single(b => Text(b.QuerySelector("strong")!) == "Variety").Click());
        cut.FindAll(".ck-strip button").Should().HaveCount(Count);
    }

    // One answer, in both parts.
    [Fact]
    public void TheClothes_AreTheVarietysAnswer()
    {
        var cut = Page(Mo);

        Tick(cut, "Clothing");

        cut.WaitForAssertion(() => (Kept.Clothing, Kept.Belongs).Should().Be((new ClothingAnswer(true, "red_jacket"), null)), PatientWaits.Guard);
        Tick(cut, "Clothing", isTicked: false);
        cut.WaitForAssertion(() => Kept.Clothing.Should().Be(new ClothingAnswer(false, "red_jacket")), PatientWaits.Guard);
    }

    [Fact]
    public void CalledFine_ItCountsAsBelonging()
    {
        var cut = Page(Mo, new Belonging(LoraKind.Character, SetTraits.Eyes));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Do(cut, () => cut.FindAll(".ck-finding").Single(f => f.TextContent.Contains("Eyes:")).QuerySelectorAll("button").Single(b => Text(b) == "It's fine").Click());

        Says(cut, "Eyes").Should().Be("1 differs, and is fine");
        Text(cut.Find(".ck-parts nav [aria-pressed=true] em")).Should().Be("Good");
    }

    [Fact]
    public void AStyle_IsLookedAtWithoutBeingAsked()
    {
        var cut = Page(i => i == 3 ? ["tree", "realistic"] : ["tree"], kind: LoraKind.Style);

        cut.FindAll(".ck-ax > label").Select(Text).Should().Equal("Drawn as", "Colours");
        (IsTicked(cut, "Drawn as"), Says(cut, "Drawn as")).Should().Be((true, "1 differs: a photo"));

        Tick(cut, "Drawn as", isTicked: false);
        cut.WaitForAssertion(() => Kept.Belongs.Should().Be(new Belonging(LoraKind.Style, SetTraits.Colours)), PatientWaits.Guard);
    }

    [Fact]
    public void OfAConcept_OneThingIsTicked()
    {
        var cut = Page(i => i == 3 ? ["1girl", "tree"] : ["1girl", "tree", "paper_lantern"], kind: LoraKind.Concept);

        Tick(cut, "Tree");
        Tick(cut, "Paper lantern");

        (IsTicked(cut, "Tree"), IsTicked(cut, "Paper lantern")).Should().Be((false, true));
        Rows(cut).Should().ContainSingle(r => r.Contains("Paper lantern: not to be seen here, but in 25 of 26"));
        cut.WaitForAssertion(() => Kept.Belongs.Should().Be(new Belonging(LoraKind.Concept, SetTraits.Thing, "paper_lantern")), PatientWaits.Guard);

        Tick(cut, "Paper lantern", isTicked: false);
        cut.WaitForAssertion(() => Kept.Belongs.Should().Be(new Belonging(LoraKind.Concept, SetTraits.None, "paper_lantern")), PatientWaits.Guard);
    }

    [Fact]
    public void EachBox_SaysWhatItDoes()
    {
        var cut = Page(Mo);

        cut.FindAll(".ck-ax > label").Should().HaveCount(6).And.OnlyContain(l => l.GetAttribute("title")!.StartsWith(Text(l) + ". "));
    }

    // A part of a bar for no picture would be a button to nothing.
    [Fact]
    public void AThingThatIsInNoPicture_HasNoPartForIt()
    {
        var cut = Page(_ => ["tree", "outdoors"], new Belonging(LoraKind.Concept, SetTraits.Thing, "paper_lantern"), LoraKind.Concept);

        Trait(cut, "Paper lantern").QuerySelectorAll(".ck-bar button").Select(Text).Should().Equal("Not seen 26");
        Says(cut, "Paper lantern").Should().Be("Not in 26 pictures");
        cut.Markup.Should().Contain("Paper lantern: not in many").And.Contain("It has to be in the pictures. Untick it when it is not what the LoRA is to learn.");
    }

    // ---------- what the third review found ----------

    // What the page does not know yet must still be there afterwards.
    [Fact]
    public void ATickWhileTheFileIsInUse_TakesNothingElseAway()
    {
        var said = new Belonging(LoraKind.Character, SetTraits.Hair | SetTraits.Skin | SetTraits.Accessories, MayChange: SetTraits.Eyes);
        Lay(Mo, said);
        CharactersLast();
        IRenderedComponent<IComponent> again;
        using (File.Open(Path.Combine(Folder, CheckFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            again = Captions();
            Press(again, "Write captions…");
            Named(again, "Hair", isNamed: true);
            Do(again, () => again.FindAll(".dlg-check input")[^1].Change(true));
            Press(again, "Write 26 captions");
            again.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        }

        Do(again, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());

        again.WaitForAssertion(() => Kept.Belongs.Should().Be(new Belonging(LoraKind.Character, SetTraits.Skin | SetTraits.Accessories, MayChange: SetTraits.Hair | SetTraits.Eyes)), PatientWaits.Guard);
    }

    // The captions follow what the check says of the clothes, and a tick of the hair is none about them.
    [Fact]
    public void AnAnswerAboutOtherClothes_IsNoneForTheCaptionsEither()
    {
        var other = new ClothingAnswer(true, "blue_dress");
        CharactersLast();
        var cut = Page(Mo, new Belonging(LoraKind.Character, SetTraits.Hair), clothing: other);
        Says(cut, "Clothing").Should().Be("Not said yet");

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Mo?v=1&step=captions"));
        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == "Clothing").QuerySelector("input")!.HasAttribute("checked").Should().BeTrue(), PatientWaits.Guard);

        Named(cut, "Hair", isNamed: true);
        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => (Kept.Belongs, Kept.Clothing).Should().Be((new Belonging(LoraKind.Character, SetTraits.None, MayChange: SetTraits.Hair), other)), PatientWaits.Guard);
    }

    private void CharactersLast()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        Settings.Settings = Settings.Settings with
        {
            CaptionDialog = new CaptionDialogSetting(new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction, 200, "")
        };
    }

    private IRenderedComponent<IComponent> Captions()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Mo?v=1&step=captions");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll("textarea").Should().HaveCountGreaterThanOrEqualTo(Count), PatientWaits.Guard);
        return cut;
    }

    private static void Press(IRenderedComponent<IComponent> cut, string text)
    {
        cut.WaitForAssertion(() => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == text && !b.HasAttribute("disabled")), PatientWaits.Guard);
        Do(cut, () => cut.FindAll("button").First(b => b.TextContent.Trim() == text).Click());
    }

    private static void Named(IRenderedComponent<IComponent> cut, string name, bool isNamed)
    {
        cut.WaitForAssertion(() => cut.FindAll(".ca-trait").Should().NotBeEmpty(), PatientWaits.Guard);
        Do(cut, () => cut.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == name).QuerySelector("input")!.Change(isNamed));
    }
}
