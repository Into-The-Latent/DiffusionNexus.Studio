using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Compare" beside the trainings of the Train step (#159).</summary>
public class CompareTrainingsTests : DatasetPagesContext
{
    public CompareTrainingsTests() => Fixture.Picture(@"Robot\V1\a.png");

    private ViewerSession? Viewer => Services.GetRequiredService<DockedViewerHost>().Session;

    private string Output(string name) => Path.Combine(Toolkit.Folders.Output, name);

    // As AI-Toolkit leaves it: its settings in its folder, and the job when it is still there.
    private void Training(string name, int steps = 3000, string trigger = "sks", string[]? prompts = null, bool isInToolkit = true, bool hasFile = true, Action<JsonNode>? change = null, int? reached = null, string? id = null, Action<JsonNode>? told = null)
    {
        var config = FakeAiToolkit.Config(name, trigger, steps);
        var process = config["config"]!["process"]![0]!;
        process["sample"]!["samples"] = new JsonArray([.. (prompts ?? [$"{trigger} in a cafe", $"{trigger} in the rain"]).Select(p => new JsonObject { ["prompt"] = p })]);
        change?.Invoke(process);
        TrainingFile.Add(Fixture.PathOf("Robot", "V1"), new StartedTraining(id ?? "id " + name, name, DateTime.UtcNow, "old", Output(name)));
        Directory.CreateDirectory(Output(name));
        if (hasFile) File.WriteAllText(Path.Combine(Output(name), ".job_config.json"), config.ToJsonString());
        var last = config.DeepClone().AsObject();
        told?.Invoke(last["config"]!["process"]![0]!);
        if (isInToolkit) Toolkit.Jobs.Insert(0, FakeAiToolkit.Job(id ?? "id " + name, name, config: last, step: reached ?? steps));
    }

    private IRenderedComponent<IComponent> Page()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=train");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".tr-row .tr-state").Select(Text).Should().NotBeEmpty().And.NotContain("Not known right now"), PatientWaits.Guard);
        return cut;
    }

    private IRenderedComponent<IComponent> Compared()
    {
        var cut = Page();
        Do(cut, () => cut.Find(".tr-compare").Click());
        cut.WaitForAssertion(() => cut.Find(".tc").TextContent.Should().NotContain("Looking at"), PatientWaits.Guard);
        return cut;
    }

    private static string Text(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Each row as "head: cell | cell".
    private static string[] Rows(IRenderedComponent<IComponent> cut, string part) =>
        [.. cut.FindAll($".tc {part} tr").Where(r => r.QuerySelector("th") is not null).Select(r => $"{Text(r.QuerySelector("th")!)}: {string.Join(" | ", r.QuerySelectorAll("td").Select(Cell))}")];

    // A thumb holds words for the case that it cannot be loaded.
    private static string Cell(IElement cell) => Text(cell.QuerySelector(".tp-file") ?? cell) is { Length: > 0 } text ? text : "-";

    [Fact]
    public void TheSettingsThatDiffer_AndTheNewestPictureOfEachPrompt_SideBySide()
    {
        Training("one", steps: 2000);
        Training("two", steps: 3000);
        MadeLora.Sample(Output("one"), 1000, 0);
        MadeLora.Sample(Output("one"), 2000, 0);
        MadeLora.Sample(Output("one"), 2000, 1);
        MadeLora.Sample(Output("two"), 3000, 0);

        var cut = Compared();

        cut.FindAll(".tc thead th .tp-step").Select(Text).Should().Equal(["two", "one"], "the newest first, as in the list");
        Rows(cut, ".tc-pics").Should().Equal("sks in a cafe: Step 3,000 | Step 2,000", "sks in the rain: - | Step 2,000");
        Rows(cut, ".tc-sets").Should().Equal("Steps: 3,000 | 2,000");
        cut.Find(".tr-compare").GetAttribute("aria-expanded").Should().Be("true");
        cut.FindAll(".tc tbody").Select(b => b.ClassName).Should().Equal(["tc-sets", "tc-pics"], "below many pictures nobody would find what differs");

        Do(cut, () => cut.Find(".tr-compare").Click());
        cut.FindAll(".tc").Should().BeEmpty();
    }

    [Fact]
    public void WithOneTraining_ThereIsNothingToCompare()
    {
        Training("one");

        Page().FindAll(".tr-compare").Should().BeEmpty();
    }

    // Each has its own word, and it is the same prompt all the same.
    [Fact]
    public void APromptIsTheSame_WhateverTheTriggerWord()
    {
        Training("one", trigger: "sks", prompts: ["sks in a cafe", "a dog"]);
        Training("two", trigger: "ohwx", prompts: ["a cat", "[trigger] in a cafe"]);
        MadeLora.Sample(Output("one"), 500, 0);
        MadeLora.Sample(Output("one"), 500, 1);
        MadeLora.Sample(Output("two"), 500, 0);
        MadeLora.Sample(Output("two"), 500, 1);

        var cut = Compared();

        Rows(cut, ".tc-pics").Should().Equal("a cat: Step 500 | -", "ohwx in a cafe: Step 500 | Step 500", "a dog: - | Step 500");
        Rows(cut, ".tc-sets").Should().Equal("Trigger word: ohwx | sks");
    }

    [Fact]
    public void ThePicturesOfTheSamePromptTwice_StayApart()
    {
        Training("one", prompts: ["a cat", "a cat"]);
        Training("two", prompts: ["a cat", "a cat"]);
        foreach (var name in new[] { "one", "two" })
        {
            MadeLora.Sample(Output(name), 500, 0);
            MadeLora.Sample(Output(name), 500, 1);
        }

        var cut = Compared();

        Rows(cut, ".tc-pics").Should().Equal("a cat: Step 500 | Step 500", "a cat: Step 500 | Step 500");
        Text(cut.Find(".tc-sets")).Should().Be("Their settings are the same. Their pictures and captions may not be: Studio does not compare these.");
    }

    [Fact]
    public void OneThatIsNotInAiToolkitAnyMore_IsComparedAllTheSame()
    {
        Training("one", steps: 2000, isInToolkit: false);
        Training("two");

        Rows(Compared(), ".tc-sets").Should().Equal("Steps: 3,000 | 2,000");
    }

    // It waits in the queue: AI-Toolkit writes the file when it begins.
    [Fact]
    public void WithoutAFile_AiToolkitsWordCounts()
    {
        Training("one", steps: 2000);
        Training("two", hasFile: false);

        Rows(Compared(), ".tc-sets").Should().Equal("Steps: 3,000 | 2,000");
    }

    [Fact]
    public void ASettingOnlyOneHas_AndSettingsNobodyKnows_AreToldApart()
    {
        Training("one", isInToolkit: false, hasFile: false);
        Training("two", change: p => p["train"]!["x"] = 5);
        Training("three");

        Rows(Compared(), ".tc-sets").Should().Equal("train.x: Not given | 5 | Not known");
    }

    [Fact]
    public void WhenOnlyOneIsKnown_ItSaysSo()
    {
        Training("one", isInToolkit: false, hasFile: false);
        Training("two");

        Text(Compared().Find(".tc-sets")).Should().Be("There is nothing to compare: the settings of only one of them are known.");
    }

    [Fact]
    public void AClick_OpensTheViewer_WhichSaysWhichTrainingItIs()
    {
        Training("one");
        Training("two");
        MadeLora.Sample(Output("one"), 500, 0);
        MadeLora.Sample(Output("two"), 750, 0);
        var cut = Compared();

        Do(cut, () => cut.Find(".tc .tp-pic").Click());

        Viewer!.Items.Select(i => i.Title).Should().Equal("two · Step 750 · sks in a cafe", "one · Step 500 · sks in a cafe");
    }

    [Fact]
    public void ANewPicture_ComesByItself_AndTheOpenOneStays()
    {
        Training("one");
        Training("two");
        MadeLora.Sample(Output("one"), 500, 0);
        MadeLora.Sample(Output("two"), 500, 0);
        var cut = Compared();
        Do(cut, () => cut.FindAll(".tc .tp-pic")[1].Click());
        var open = Viewer!.Current;

        MadeLora.Sample(Output("two"), 750, 0);
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Rows(cut, ".tc-pics").Should().Equal("sks in a cafe: Step 750 | Step 500"), PatientWaits.Guard);
        cut.WaitForAssertion(() => Viewer!.Items.Select(i => i.Title).Should().Contain(t => t.Contains("Step 750")), PatientWaits.Guard);
        Viewer!.Current.Should().BeSameAs(open);
    }

    // The user deleted a bad one in AI-Toolkit, folder and all, and took its name again. The row of the old one is still in the list.
    [Fact]
    public void TwoOfOneFolder_AreNotTakenForEachOther()
    {
        Training("one", steps: 2000, id: "old");
        Toolkit.Jobs.Clear();
        Training("one", steps: 3000, id: "new");
        MadeLora.Sample(Output("one"), 3000, 0);
        var cut = Compared();

        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        Do(cut, () => cut.Find(".tc .tp-pic").Click());

        Viewer!.Items.Should().ContainSingle();
        Rows(cut, ".tc-pics").Should().Equal("sks in a cafe: Step 3,000 | -");
        cut.FindAll(".tc .tp-none").Select(Text).Should().Equal("one: Its folder was deleted, and a newer training of that name has it now.");
        Text(cut.Find(".tc-sets")).Should().Contain("the settings of only one of them are known");
    }

    // A job in AI-Toolkit may have been changed since.
    [Fact]
    public void WhatItRanWith_CountsBeforeWhatTheJobSaysNow()
    {
        Training("one", steps: 2000, told: p => p["train"]!["steps"] = 9000, reached: 2000);
        Training("two");

        Rows(Compared(), ".tc-sets").Should().Equal("Steps: 3,000 | 2,000");
    }

    // Else it looks like one that was finished with the same settings.
    [Fact]
    public void OneThatWasStoppedEarly_SaysHowFarItGot()
    {
        Training("one", reached: 700);
        Training("two");
        Training("three", isInToolkit: false);

        Rows(Compared(), ".tc-sets").Should().Equal("Trained until: Not known | Step 3,000 | Step 700");
    }

    [Fact]
    public void AnotherNumberOfPictures_IsSaid()
    {
        foreach (var (name, count) in new[] { ("one", 1), ("two", 3) })
        {
            for (var i = 0; i < count; i++) Fixture.Picture($@"copy {name}\{i}.png");
            Training(name, change: p => p["datasets"]![0]!["folder_path"] = Fixture.PathOf("copy " + name));
        }

        var cut = Compared();

        Rows(cut, ".tc-sets").Should().Equal("Pictures: 3 | 1");
        Text(cut.Find(".tc-sets")).Should().EndWith("Their settings are the same.", "the row above says that the set was another one");
    }

    [Fact]
    public void TheSameNumberOfPictures_IsNoDifference()
    {
        foreach (var name in new[] { "one", "two" })
        {
            Fixture.Picture($@"copy {name}\1.png");
            Training(name, change: p => p["datasets"]![0]!["folder_path"] = Fixture.PathOf("copy " + name));
        }

        Text(Compared().Find(".tc-sets")).Should().Be("Their settings are the same. Their pictures and captions may not be: Studio does not compare these.");
    }

    // From 4 on the "steps that fit" say nothing, but here it is only a number.
    [Fact]
    public void TheNumberOfPictures_IsSaid_WhateverTheBatchSizeIs()
    {
        foreach (var (name, count) in new[] { ("one", 1), ("two", 3) })
        {
            for (var i = 0; i < count; i++) Fixture.Picture($@"copy {name}\{i}.png");
            Training(name, change: p => (p["datasets"]![0]!["folder_path"], p["train"]!["batch_size"]) = (Fixture.PathOf("copy " + name), 8));
        }

        Rows(Compared(), ".tc-sets").Should().Equal("Pictures: 3 | 1");
    }

    [Fact]
    public void TheSameSettings_AreNotSaidOfOneNobodyKnows()
    {
        Training("one", isInToolkit: false, hasFile: false);
        Training("two");
        Training("three");

        Text(Compared().Find(".tc-sets")).Should().Be("The settings that are known are the same. Those of one are not known. Their pictures and captions may not be: Studio does not compare these.");
    }

    // It is gone from AI-Toolkit, and what it left tells how far it got.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneThatAiToolkitHasForgotten_StillSaysHowFarItGot(bool byItsPictures)
    {
        Training("one", isInToolkit: false);
        Training("two", reached: 0);
        if (byItsPictures) MadeLora.Sample(Output("one"), 700, 0);
        else MadeLora.Save(Output("one"), "one_000000700");

        Rows(Compared(), ".tc-sets").Should().Equal("Trained until: Step 0 | Step 700");
    }

    // AI-Toolkit's own example prompts begin with "woman".
    [Fact]
    public void ATriggerWordThatIsACommonOne_DoesNotKeepTheSamePromptApart()
    {
        Training("one", trigger: "woman", prompts: ["woman with red hair", "a woman in a cafe"]);
        Training("two", trigger: "sks", prompts: ["woman with red hair", "a sks in a cafe"]);
        foreach (var name in new[] { "one", "two" })
        {
            MadeLora.Sample(Output(name), 500, 0);
            MadeLora.Sample(Output(name), 500, 1);
        }

        Rows(Compared(), ".tc-pics").Should().Equal("woman with red hair: Step 500 | Step 500", "a sks in a cafe: Step 500 | Step 500");
    }

    // Half a character: a text that was cut in the middle of one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASettingThatCannotBeRead_BreaksNothing(bool isInItsName)
    {
        Training("one", isInToolkit: false);
        Training("two");
        var file = Path.Combine(Output("one"), ".job_config.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"train\":{", isInItsName ? "\"\\ud83d\":1,\"train\":{" : "\"train\":{\"x\":\"\\ud83d\",", StringComparison.Ordinal));

        var cut = Compared();

        if (isInItsName) Text(cut.Find(".tc-sets")).Should().Contain("only one of them are known");
        else Rows(cut, ".tc-sets").Should().Equal("train.x: Not given | A text that cannot be read");
    }

    // A drive that sleeps, or a program that keeps the folder for itself.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [Fact]
    public void AFolderThatCannotBeRead_KeepsWhatWasKnown()
    {
        Training("one", steps: 2000);
        Training("two");
        MadeLora.Sample(Output("one"), 500, 0);
        MadeLora.Sample(Output("two"), 500, 0);
        var cut = Compared();
        Do(cut, () => cut.FindAll(".tc .tp-pic")[1].Click());
        var open = Viewer!.Current;

        using (var denied = DiffusionNexus.Studio.Core.Tests.Support.DeniedFolder.Create(Path.Combine(Output("one"), "samples")))
        {
            if (denied is null) return; // this account may read everything

            Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());
            cut.WaitForAssertion(() => cut.FindAll(".tc .tp-none").Select(Text).Should().ContainSingle().Which.Should().StartWith("one: The folder of the training cannot be read right now"), PatientWaits.Guard);
            Rows(cut, ".tc-pics").Should().Equal("sks in a cafe: Step 500 | Step 500");
            Viewer!.Current.Should().BeSameAs(open);

            // The next looks find the same, and say nothing new.
            for (var i = 0; i < 20; i++) Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        }

        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        cut.WaitForAssertion(() => cut.FindAll(".tc .tp-none").Should().BeEmpty(), PatientWaits.Guard);
        CompareLog.Messages.Should().ContainSingle().Which.Should().Be("The folder of a training that is compared cannot be read");
        CompareLog.NoMessageHolds("one");
    }

    [Fact]
    public void TheOneThatIsLookedAt_IsMarked_AndItsViewerGoesWithTheTable()
    {
        Training("one");
        Training("two");
        MadeLora.Sample(Output("one"), 500, 0);
        MadeLora.Sample(Output("two"), 500, 0);
        var cut = Compared();

        Do(cut, () => cut.FindAll(".tc .tp-pic")[0].Click());
        Do(cut, () => Viewer!.Next());

        cut.WaitForAssertion(() => cut.FindAll(".tc .tp-pic").Select(p => p.ClassList.Contains("on")).Should().Equal(false, true), PatientWaits.Guard);
        Do(cut, () => cut.Find(".tr-compare").Click());
        Viewer.Should().BeNull();
    }

    [Fact]
    public void SfwMode_NamesNoFile()
    {
        Training("one", change: p => p["network"]!["pretrained_lora_path"] = @"D:\loras\secret.safetensors");
        Training("two");
        var cut = Compared();
        Rows(cut, ".tc-sets").Should().Equal("Goes on from the LoRA: Not given | secret.safetensors");

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => Rows(cut, ".tc-sets").Should().Equal("Goes on from the LoRA: Not given | A file on this PC"), PatientWaits.Guard);
        cut.Markup.Should().NotContain("secret");
    }

    [Fact]
    public void WhenOneIsRemovedFromTheList_NothingIsLeftToCompare()
    {
        Training("one", isInToolkit: false);
        Training("two");
        var cut = Compared();

        Do(cut, () => cut.FindAll(".tr-tools button").Single(b => b.TextContent == "Remove from this list").Click());

        cut.WaitForAssertion(() => cut.FindAll(".tr-row").Should().ContainSingle(), PatientWaits.Guard);
        cut.FindAll(".tc, .tr-compare").Should().BeEmpty();

        // Nor does it open by itself with the next one.
        Training("three");
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        cut.WaitForAssertion(() => cut.FindAll(".tr-compare").Should().ContainSingle(), PatientWaits.Guard);
        cut.FindAll(".tc").Should().BeEmpty();
    }
}
