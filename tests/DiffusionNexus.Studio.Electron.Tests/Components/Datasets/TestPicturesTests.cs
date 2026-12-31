using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Test pictures" on a training of the Train step (#153).</summary>
public class TestPicturesTests : DatasetPagesContext
{
    private readonly string _output;

    public TestPicturesTests()
    {
        Fixture.Picture(@"Robot\V1\a.png");
        _output = Path.Combine(Toolkit.Folders.Output, "Robot_V1");
        TrainingFile.Add(Folder, new StartedTraining("new", "Robot_V1", DateTime.UtcNow, "old", _output));
        Job(ToolkitStatus.Running, step: 600);
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    private ViewerSession? Viewer => Services.GetRequiredService<DockedViewerHost>().Session;

    private void Job(ToolkitStatus status, int step = 0, params string[] prompts)
    {
        var config = FakeAiToolkit.Config("Robot_V1", "sks", 3000);
        config["config"]!["process"]![0]!["sample"]!["samples"] = new JsonArray([.. (prompts.Length > 0 ? prompts : ["sks in a cafe", "sks in the rain"]).Select(p => new JsonObject { ["prompt"] = p })]);
        Toolkit.Jobs.RemoveAll(j => j.Id == "new");
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", status, config: config, step: step));
    }

    private void Pictures(int step, int prompts = 2)
    {
        for (var prompt = 0; prompt < prompts; prompt++) MadeLora.Sample(_output, step, prompt);
    }

    private IRenderedComponent<IComponent> Page()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=train");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => Text(cut.Find(".tr-row .tr-state")).Should().NotBe("Not known right now"), PatientWaits.Guard);
        return cut;
    }

    private IRenderedComponent<IComponent> OpenPictures()
    {
        var cut = Page();
        Do(cut, () => Button(cut).Click());
        cut.WaitForAssertion(() => cut.Find(".tp").TextContent.Should().NotContain("Looking for"), PatientWaits.Guard);
        return cut;
    }

    // What the window's focus brings about.
    private void LookAgain(IRenderedComponent<IComponent> cut) => Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

    private static IElement Button(IRenderedComponent<IComponent> cut) => cut.FindAll(".tr-tools button").Single(b => b.TextContent == "Test pictures");

    private static string Text(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string[] Heads(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".tp thead th").Select(h => string.Join(' ', h.Children.Select(Text)))];

    [Fact]
    public void ATableOfStepsAndPrompts_TheNewestFirst()
    {
        MadeLora.Save(_output, "Robot_V1_000000500");
        Pictures(0);
        Pictures(250, prompts: 1);
        Pictures(500);

        var cut = OpenPictures();

        Heads(cut).Should().Equal("Step 500 Add…", "Step 250 no file", "Before it learned");
        cut.FindAll(".tp tbody th").Select(Text).Should().Equal("sks in a cafe", "sks in the rain");
        cut.FindAll(".tp tbody tr").Select(r => r.QuerySelectorAll("td").Select(d => d.QuerySelectorAll(".tp-pic").Length).ToArray()).Should().BeEquivalentTo(new[] { new[] { 1, 1, 1 }, [1, 0, 1] }, o => o.WithStrictOrdering());
        Button(cut).GetAttribute("aria-expanded").Should().Be("true");

        Do(cut, () => Button(cut).Click());
        cut.FindAll(".tp").Should().BeEmpty();
    }

    [Fact]
    public void AClick_OpensTheViewer_WhichGoesThroughTheTable()
    {
        Pictures(250);
        Pictures(500);
        var cut = OpenPictures();

        Do(cut, () => cut.FindAll(".tp tbody tr")[1].QuerySelector(".tp-pic")!.Click());

        Viewer!.Current!.Title.Should().Be("Step 500 · sks in the rain");
        Viewer.Items.Select(i => i.Title).Should().Equal("Step 500 · sks in a cafe", "Step 250 · sks in a cafe", "Step 500 · sks in the rain", "Step 250 · sks in the rain");
        Viewer.Current.Should().BeAssignableTo<IGenerationInfoItem>().Which.Info!.Prompt.Should().Be("sks in the rain");
        Viewer.Current.AspectRatio.Should().BeApproximately(8 / 12.0, .001);
    }

    // The one that is looked at stays the same, and the new step is in the viewer too.
    [Fact]
    public void ANewStep_ComesByItself_AndLeavesTheOpenPictureAlone()
    {
        Pictures(250);
        var cut = OpenPictures();
        Do(cut, () => cut.Find(".tp-pic").Click());
        var open = Viewer!.Current;

        Pictures(500);
        LookAgain(cut);

        cut.WaitForAssertion(() => Heads(cut).Should().Equal("Step 500 no file", "Step 250 no file"), PatientWaits.Guard);
        cut.WaitForAssertion(() => Viewer.Items.Should().HaveCount(4), PatientWaits.Guard);
        Viewer.Current.Should().BeSameAs(open);
        Viewer.IsClosed.Should().BeFalse();
    }

    // It is written in place: what was read of it before is another file.
    [Fact]
    public async Task APictureThatWasNotWhole_IsShownAnew()
    {
        var path = MadeLora.Sample(_output, 250, 0);
        var whole = File.ReadAllBytes(path);
        File.WriteAllBytes(path, whole[..20]);
        var cut = OpenPictures();
        var before = cut.Find(".tp-pic img").GetAttribute("src");

        File.WriteAllBytes(path, whole);
        LookAgain(cut);

        await Wait.Until(() => { var now = before; Do(cut, () => now = cut.Find(".tp-pic img").GetAttribute("src")); return now != before; }, "the whole picture");
    }

    [Fact]
    public void Add_OpensTheDialogWithThatStep()
    {
        Settings.Settings = Settings.Settings with { Imported = Settings.Settings.Imported with { LoraFolders = [new FolderSetting(Fixture.Other, true)] } };
        foreach (var step in new[] { 250, 500 })
        {
            MadeLora.Save(_output, $"Robot_V1_{step:D9}");
            Pictures(step);
        }

        var cut = OpenPictures();

        Do(cut, () => cut.FindAll(".tp-add")[1].Click());
        cut.WaitForAssertion(() => Text(cut.Find(".td-step.on .td-name")).Should().Be("Step 250"), PatientWaits.Guard);

        // The button of the row begins with the newest, whatever was chosen before.
        Do(cut, () => cut.FindAll(".dlg button").Single(b => b.TextContent == "Cancel").Click());
        Do(cut, () => cut.FindAll(".tr-tools button").Single(b => b.TextContent == "Add to my LoRAs…").Click());
        cut.WaitForAssertion(() => Text(cut.Find(".td-step.on .td-name")).Should().Be("Step 500"), PatientWaits.Guard);
    }

    [Fact]
    public void AStepThatWasAdded_SaysSo()
    {
        MadeLora.Save(_output, "Robot_V1_000000250");
        Pictures(250);
        TrainingFile.NoteAdded(Folder, "new", new AddedLora(250, @"D:\loras\a.safetensors"));

        Heads(OpenPictures()).Should().Equal("Step 250 In your LoRAs");
    }

    [Theory]
    [InlineData(ToolkitStatus.Running, "There are no test pictures yet. AI-Toolkit makes them while it trains.")]
    [InlineData(ToolkitStatus.Completed, "There are no test pictures of it, or its folder was deleted.")]
    public void WithoutPictures_TheReasonIsSaid(ToolkitStatus status, string text)
    {
        Job(status, step: 600);

        Text(OpenPictures().Find(".tp")).Should().Be(text);
    }

    [Fact]
    public void ATrainingWithoutTestPrompts_SaysThatItMakesNone()
    {
        Job(ToolkitStatus.Running, 600);
        Toolkit.Jobs[0].Config!["config"]!["process"]![0]!["sample"]!["samples"] = new JsonArray();

        Text(OpenPictures().Find(".tp")).Should().Be("This training makes no test pictures: its settings have no test prompt.");
    }

    // AI-Toolkit is off, or has forgotten the job.
    [Fact]
    public void AJobThatIsGone_StillHasItsPictures()
    {
        Pictures(250);
        Toolkit.Jobs.RemoveAll(j => j.Id == "new");

        OpenPictures().FindAll(".tp tbody th").Select(Text).Should().Equal("Prompt 1", "Prompt 2");
    }

    [Fact]
    public void AVersionThatSfwModeHides_TakesItsPicturesAlong()
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "1": true } }""");
        Mode.Mode = ContentMode.Nsfw;
        Pictures(250);
        var cut = OpenPictures();
        Do(cut, () => cut.Find(".tp-pic").Click());
        var viewer = Viewer!;

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => cut.FindAll(".tp").Should().BeEmpty(), PatientWaits.Guard);
        viewer.IsClosed.Should().BeTrue();
    }

    // AI-Toolkit keeps only its newest files. The user's copy is not one of them.
    [Fact]
    public void AStepThatWasAdded_SaysSo_AlsoWhenAiToolkitHasDeletedItsFile()
    {
        Pictures(250);
        TrainingFile.NoteAdded(Folder, "new", new AddedLora(250, @"D:\loras\a.safetensors"));

        Heads(OpenPictures()).Should().Equal("Step 250 In your LoRAs");
    }

    [Fact]
    public void AStepThatIsSavedLater_CanBeAddedWithoutAnotherClick()
    {
        Pictures(250);
        var cut = OpenPictures();
        Heads(cut).Should().Equal("Step 250 no file");

        MadeLora.Save(_output, "Robot_V1_000000250");
        LookAgain(cut);

        cut.WaitForAssertion(() => Heads(cut).Should().Equal("Step 250 Add…"), PatientWaits.Guard);
    }

    // Between the look and the click AI-Toolkit may delete it.
    [Fact]
    public void Add_OfAStepThatIsGoneByNow_SaysThatAnotherOneIsChosen()
    {
        foreach (var step in new[] { 250, 500 })
        {
            MadeLora.Save(_output, $"Robot_V1_{step:D9}");
            Pictures(step);
        }

        var cut = OpenPictures();
        foreach (var file in Directory.GetFiles(_output, "*000000250*")) File.Delete(file);

        Do(cut, () => cut.FindAll(".tp-add")[1].Click());

        cut.WaitForAssertion(() => Text(cut.Find(".td-gone")).Should().Be("The file of step 250 is not there any more. The newest one is chosen."), PatientWaits.Guard);
        Text(cut.Find(".td-step.on .td-name")).Should().Be("Step 500");
        Do(cut, () => cut.Find(".td-step input").Change(true));
        cut.FindAll(".td-gone").Should().BeEmpty();
    }

    // The question was put to AI-Toolkit, and the pictures were there first.
    [Fact]
    public void APromptThatBecomesKnown_IsShown_AndTheOpenPictureStays()
    {
        Pictures(250);
        var job = Toolkit.Jobs.Single(j => j.Id == "new");
        Toolkit.Jobs.Remove(job);
        var cut = OpenPictures();
        Do(cut, () => cut.Find(".tp-pic").Click());
        var open = Viewer!.Current!;
        open.Title.Should().Be("Step 250");
        var told = 0;
        Viewer.Changed += () => told++;

        Toolkit.Jobs.Insert(0, job);
        LookAgain(cut);

        cut.WaitForAssertion(() => cut.FindAll(".tp tbody th").Select(Text).Should().Equal("sks in a cafe", "sks in the rain"), PatientWaits.Guard);
        cut.WaitForAssertion(() => open.Title.Should().Be("Step 250 · sks in a cafe"), PatientWaits.Guard);
        Viewer.Current.Should().BeSameAs(open);
        open.Should().BeAssignableTo<IGenerationInfoItem>().Which.Info!.Prompt.Should().Be("sks in a cafe");
        cut.Find(".tp-pic").GetAttribute("title").Should().Be(open.Title);
        told.Should().BePositive("the viewer draws itself only when it is told");
    }

    // AI-Toolkit puts the word in when it makes the picture.
    [Fact]
    public void ThePlaceOfTheTriggerWord_IsFilled()
    {
        Job(ToolkitStatus.Running, 600, "[trigger] in a cafe", "[name] in the rain");
        Pictures(250);

        OpenPictures().FindAll(".tp tbody th").Select(Text).Should().Equal("sks in a cafe", "sks in the rain");
    }

    // Review round 2. The mouse and the arrow keys go on in the viewer; the table says where he was.
    [Fact]
    public void ThePictureThatWasLookedAtLast_IsMarked()
    {
        // While it trains the list draws itself every few seconds, and would hide a choice that draws nothing.
        Job(ToolkitStatus.Completed, step: 500);
        Pictures(250);
        Pictures(500);
        var cut = OpenPictures();
        cut.FindAll(".tp-pic.on").Should().BeEmpty();
        Do(cut, () => cut.Find(".tp-pic").Click());

        Do(cut, () => Viewer!.Next());

        cut.WaitForAssertion(() => cut.FindAll(".tp-pic.on").Should().ContainSingle().Which.GetAttribute("title").Should().Be("Step 250 · sks in a cafe"), PatientWaits.Guard);
        Do(cut, () => Services.GetRequiredService<DockedViewerHost>().Session!.Close());
        cut.FindAll(".tp-pic.on").Should().ContainSingle();
    }

    // One of several: the viewer goes on, and says nothing of SFW mode.
    [Fact]
    public void AnOpenPictureThatIsGone_IsLeftWithoutAWord()
    {
        Pictures(250);
        Pictures(500);
        var cut = OpenPictures();
        Do(cut, () => cut.Find(".tp-pic").Click());

        File.Delete(Path.Combine(_output, "samples", "1000__000000500_0.jpg"));
        LookAgain(cut);

        cut.WaitForAssertion(() => cut.FindAll(".tp-pic").Should().HaveCount(3), PatientWaits.Guard);
        Do(cut, () =>
        {
            Viewer!.Items.Should().HaveCount(3);
            Viewer.HiddenNote.Should().BeNull();
            Viewer.Current.Should().NotBeNull();
        });
    }

    // AI-Toolkit is just writing the last file: its step is not known yet.
    [Fact]
    public void AStepThatIsKnownLater_CountsAsAdded()
    {
        MadeLora.Save(_output, "Robot_V1");
        Pictures(3000);
        TrainingFile.NoteAdded(Folder, "new", new AddedLora(3000, "x"));
        var cut = OpenPictures();
        Heads(cut).Should().Equal("Step 3,000 Add…");

        MadeLora.Save(_output, "Robot_V1", step: 3000);
        LookAgain(cut);

        cut.WaitForAssertion(() => Heads(cut).Should().Equal("Step 3,000 In your LoRAs"), PatientWaits.Guard);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void WhileTheFolderCannotBeRead_WhatWasKnownStays()
    {
        Pictures(250);
        var cut = OpenPictures();
        Do(cut, () => cut.Find(".tp-pic").Click());
        var open = Viewer!.Current;

        using (var denied = DeniedFolder.Create(Path.Combine(_output, "samples")))
        {
            if (denied is null) return; // This user may read everything.
            LookAgain(cut);
            cut.WaitForAssertion(() => cut.FindAll("p.tp-none").Should().ContainSingle(), PatientWaits.Guard);
            cut.FindAll(".tp-pic").Should().HaveCount(2);
            Viewer.Current.Should().BeSameAs(open);
        }

        LookAgain(cut);
        cut.WaitForAssertion(() => cut.FindAll("p.tp-none").Should().BeEmpty(), PatientWaits.Guard);
        cut.FindAll(".tp-pic").Should().HaveCount(2);
    }

    [Fact]
    public void WhenAllPicturesAreGone_TheViewerDoesNotBlameSfwMode()
    {
        Pictures(250, prompts: 1);
        var cut = OpenPictures();
        Do(cut, () => cut.Find(".tp-pic").Click());
        var viewer = Viewer!;

        Directory.Delete(Path.Combine(_output, "samples"), recursive: true);
        LookAgain(cut);

        cut.WaitForAssertion(() => cut.FindAll(".tp-pic").Should().BeEmpty(), PatientWaits.Guard);

        // The table draws itself while the viewer is being told: on the page's thread both are done.
        Do(cut, () => (viewer.EmptyText, viewer.HiddenNote).Should().Be(("The test pictures are not there any more.", null)));
    }
}
