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
    private void Training(string name, int steps = 3000, string trigger = "sks", string[]? prompts = null, bool isInToolkit = true, bool hasFile = true, Action<JsonNode>? change = null)
    {
        var config = FakeAiToolkit.Config(name, trigger, steps);
        var process = config["config"]!["process"]![0]!;
        process["sample"]!["samples"] = new JsonArray([.. (prompts ?? [$"{trigger} in a cafe", $"{trigger} in the rain"]).Select(p => new JsonObject { ["prompt"] = p })]);
        change?.Invoke(process);
        TrainingFile.Add(Fixture.PathOf("Robot", "V1"), new StartedTraining("id " + name, name, DateTime.UtcNow, "old", Output(name)));
        Directory.CreateDirectory(Output(name));
        if (hasFile) File.WriteAllText(Path.Combine(Output(name), ".job_config.json"), config.ToJsonString());
        if (isInToolkit) Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("id " + name, name, config: config, step: steps));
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
        Text(cut.Find(".tc-sets")).Should().Be("Their settings are the same.");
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

        Rows(Compared(), ".tc-sets").Should().Equal("train.x: Not set | 5 | Not known");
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
        Viewer!.Current.Should().BeSameAs(open);
    }

    [Fact]
    public void SfwMode_NamesNoFile()
    {
        Training("one", change: p => p["network"]!["pretrained_lora_path"] = @"D:\loras\secret.safetensors");
        Training("two");
        var cut = Compared();
        Rows(cut, ".tc-sets").Should().Equal("Goes on from the LoRA: Not set | secret.safetensors");

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => Rows(cut, ".tc-sets").Should().Equal("Goes on from the LoRA: Not set | A file on this PC"), PatientWaits.Guard);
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
    }
}
