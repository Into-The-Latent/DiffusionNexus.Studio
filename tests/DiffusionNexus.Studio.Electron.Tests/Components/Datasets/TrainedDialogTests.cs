using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Add to my LoRAs…" on a training of the Train step: which step, its name, and where it goes.</summary>
public class TrainedDialogTests : DatasetPagesContext
{
    private const string Add = "Add to my LoRAs…";
    private readonly string _output;
    private readonly string _loras;

    public TrainedDialogTests()
    {
        Fixture.Picture(@"Robot\V1\a.png");
        CheckFile.Change(Folder, r => r with { Settings = r.Settings with { Trigger = "from the check" } });
        _output = Path.Combine(Toolkit.Folders.Output, "Robot_V1");
        _loras = Directory.CreateDirectory(Path.Combine(Fixture.Other, "loras")).FullName;
        LoraFolders(new FolderSetting(_loras, true));
        TrainingFile.Add(Folder, new StartedTraining("new", "Robot_V1", DateTime.UtcNow, "old", _output));
        Job(ToolkitStatus.Completed, FluxJob());
        foreach (var step in new[] { 250, 2500 })
        {
            MadeLora.Save(_output, $"Robot_V1_{step:D9}");
            for (var prompt = 0; prompt < 2; prompt++) MadeLora.Sample(_output, step, prompt);
        }

        MadeLora.Save(_output, "Robot_V1", fill: 3);
        MadeLora.Sample(_output, 3000, 0);
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    private void LoraFolders(params FolderSetting[] folders) => Settings.Settings = Settings.Settings with { Imported = Settings.Settings.Imported with { LoraFolders = folders } };

    private static JsonObject FluxJob()
    {
        var config = FakeAiToolkit.Config("Robot_V1", "sks", 3000);
        config["config"]!["process"]![0]!["model"]!["name_or_path"] = "black-forest-labs/FLUX.1-dev";
        return config;
    }

    private void Job(ToolkitStatus status, JsonObject config, int step = 3000)
    {
        Toolkit.Jobs.RemoveAll(j => j.Id == "new");
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", status, config: config, step: step));
    }

    private IRenderedComponent<IComponent> Page()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=train");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => Text(cut.Find(".tr-row .tr-state")).Should().NotBe("Not known right now"), PatientWaits.Guard);
        return cut;
    }

    private IRenderedComponent<IComponent> OpenDialog()
    {
        var cut = Page();
        Press(cut, Add);
        cut.WaitForAssertion(() => cut.FindAll(".dlg .td-asking").Should().BeEmpty(), PatientWaits.Guard);
        return cut;
    }

    private static void Press(IRenderedComponent<IComponent> cut, string text) => Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click());

    private static string Text(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Value(IRenderedComponent<IComponent> cut, string css) => cut.Find(css).GetAttribute("value") ?? "";

    private static IElement Go(IRenderedComponent<IComponent> cut) => cut.Find(".dlg-go");

    private static string[] Steps(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".td-step").Select(s => Text(s.QuerySelector(".td-name")!) + (s.ClassList.Contains("on") ? " *" : ""))];

    [Fact]
    public void TheDialog_ProposesTheLastStep_AndEverythingElse()
    {
        var cut = OpenDialog();

        cut.Find(".dlg h3").TextContent.Should().Be("Add Robot_V1 to my LoRAs");
        Steps(cut).Should().Equal("Last step *", "Step 2,500", "Step 250");
        cut.FindAll(".td-step").Select(s => s.QuerySelectorAll(".td-pic").Length).Should().Equal(1, 2, 2);
        (Value(cut, ".td-lora"), Value(cut, ".td-trigger"), Value(cut, ".td-base"), Value(cut, ".td-folder")).Should().Be(("Robot_V1", "sks", "Flux.1 D", _loras));
        cut.Find(".td-by-base").HasAttribute("checked").Should().BeTrue();
        Text(cut.Find(".dlg-sum")).Should().Be(@"Flux.1 D\Robot_V1.safetensors");
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // By a picture: that one is the card's.
    [Fact]
    public void AStepThatIsChosenByItsPicture_IsAdded_AndTheRowSaysSo()
    {
        var cut = OpenDialog();
        Do(cut, () => cut.FindAll(".td-step")[1].QuerySelectorAll(".td-pic")[1].Click());
        Steps(cut).Should().Equal("Last step", "Step 2,500 *", "Step 250");
        cut.FindAll(".td-pic[aria-pressed=true]").Should().ContainSingle();
        Do(cut, () => cut.Find(".td-lora").Input("My robot"));
        Do(cut, () => cut.Find(".td-trigger").Input(" rob0t "));
        Do(cut, () => cut.Find(".td-base").Change("Illustrious"));
        Do(cut, () => cut.Find(".td-by-base").Change(false));
        Text(cut.Find(".dlg-sum")).Should().Be("My robot_2500.safetensors");

        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("My robot, Step 2,500 is in your LoRAs."), PatientWaits.Guard);
        cut.FindAll(".dlg").Should().BeEmpty();
        var lora = Loras.Own.Single();
        (lora.Name, lora.VersionName, lora.BaseModel, lora.IsNsfw, lora.TriggerWords.Single()).Should().Be(("My robot", "Step 2,500", "Illustrious", false, "rob0t"));
        Directory.GetFiles(_loras).Select(Path.GetFileName).Should().BeEquivalentTo("My robot_2500.safetensors", "My robot_2500.preview.jpg");
        cut.WaitForAssertion(() => Text(cut.Find(".tr-added")).Should().Be("In your LoRAs: step 2,500"), PatientWaits.Guard);

        Press(cut, Add);
        cut.WaitForAssertion(() => cut.FindAll(".td-step .td-has").Should().ContainSingle(), PatientWaits.Guard);
        Text(cut.FindAll(".td-step")[1].QuerySelector(".td-has")!).Should().Be("In your LoRAs");
    }

    [Fact]
    public void AStepWithoutPictures_IsChosenByItsName()
    {
        Directory.Delete(Path.Combine(_output, "samples"), recursive: true);
        var cut = OpenDialog();

        Do(cut, () => cut.FindAll(".td-step input[type=radio]")[2].Change("on"));

        Steps(cut).Should().Equal("Last step", "Step 2,500", "Step 250 *");
        cut.FindAll(".td-pic, .td-big").Should().BeEmpty();
        Do(cut, () => Go(cut).Click());
        cut.WaitForAssertion(() => Loras.Own.Should().ContainSingle().Which.Picture.Should().BeNull(), PatientWaits.Guard);
    }

    // A wrong folder and a wrong filter are worse than one more click.
    [Fact]
    public void AModelStudioIsNotSureOf_HasToBeSaid()
    {
        Job(ToolkitStatus.Completed, FakeAiToolkit.Config("Robot_V1", "sks", 3000));
        var cut = OpenDialog();
        Value(cut, ".td-base").Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        Do(cut, () => cut.Find(".td-base").Change("SDXL 1.0"));

        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // The job was deleted in AI-Toolkit, and its folder is still there.
    [Fact]
    public void WithoutTheJob_TheCheckKnowsTheTriggerWord()
    {
        Toolkit.Jobs.RemoveAll(j => j.Id == "new");

        var cut = OpenDialog();

        (Value(cut, ".td-trigger"), Value(cut, ".td-base")).Should().Be(("from the check", ""));
        Steps(cut).Should().HaveCount(3);
    }

    [Theory]
    [InlineData(ToolkitStatus.Queued, 0, false)]
    [InlineData(ToolkitStatus.Running, 0, false)]
    [InlineData(ToolkitStatus.Stopped, 0, false)]
    [InlineData(ToolkitStatus.Running, 300, true)]
    [InlineData(ToolkitStatus.Stopped, 300, true)]
    [InlineData(ToolkitStatus.Error, 300, true)]
    [InlineData(ToolkitStatus.Completed, 0, true)]
    public void TheButton_IsThere_OnceSomethingMayBeSaved(ToolkitStatus status, int step, bool isThere)
    {
        Job(status, FluxJob(), step);

        Page().FindAll(".tr-row button").Any(b => Text(b) == Add).Should().Be(isThere);
    }

    [Fact]
    public void WhenNothingIsSaved_ItIsSaid()
    {
        Directory.Delete(_output, recursive: true);

        var cut = OpenDialog();

        Text(cut.Find(".td-none")).Should().Be("AI-Toolkit has saved nothing of this training yet, or its folder was deleted.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void WithoutALoraFolder_NothingCanBeAdded()
    {
        LoraFolders(new FolderSetting(_loras, false));

        var cut = OpenDialog();

        Text(cut.Find(".td-no-folder")).Should().StartWith("No LoRA folder is set.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void TheFolders_AreTheEnabledOnes_AndTheDownloadsOneIsChosen()
    {
        var second = Directory.CreateDirectory(Path.Combine(Fixture.Other, "second")).FullName;
        LoraFolders(new(_loras, true), new("", true), new(_loras + "\\", true), new(second, true), new(Path.Combine(Fixture.Other, "off"), false));
        Settings.Settings = Settings.Settings with { LoraDownloadFolder = second, LoraSortByBaseModel = false };

        var cut = OpenDialog();

        cut.FindAll(".td-folder option").Select(Text).Should().Equal(_loras, second);
        Value(cut, ".td-folder").Should().Be(second);
        cut.Find(".td-by-base").HasAttribute("checked").Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/b")]
    public void ANameThatIsNone_IsSaid(string name)
    {
        var cut = OpenDialog();

        Do(cut, () => cut.Find(".td-lora").Input(name));

        Text(cut.Find(".dlg-error")).Should().StartWith("A name");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void WhenItFails_TheDialogStays_AndSaysWhy()
    {
        Loras.AddError = new InvalidOperationException("secret");
        var cut = OpenDialog();
        Do(cut, () => cut.Find(".td-lora").Input("mine"));

        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => Text(cut.Find(".dlg-error")).Should().StartWith("Studio's library could not take the LoRA"), PatientWaits.Guard);
        Value(cut, ".td-lora").Should().Be("mine");
        cut.FindAll(".toast, .tr-added").Should().BeEmpty();
    }

    [Fact]
    public void WhatWasTrainedOnAnNsfwVersion_IsNsfw_AndThatIsSaid()
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "1": true } }""");
        var cut = OpenDialog();
        Text(cut.Find(".tr-note")).Should().Be("The LoRA is marked NSFW, because this version is.");

        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => Loras.Own.Should().ContainSingle().Which.IsNsfw.Should().BeTrue(), PatientWaits.Guard);
    }

    // The library has it by then, and the page that would say so is gone.
    [Fact]
    public async Task WhenTheVersionIsHiddenMeanwhile_NothingIsNamed()
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "1": true } }""");
        var cut = OpenDialog();
        var gate = new TaskCompletionSource();
        Loras.BeforeOwn = gate.Task;
        cut.Find(".dlg-go").Click();
        await Wait.Until(() => Loras.Own.Count == 1, "the library to be asked");

        Do(cut, () => _ = Mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
        gate.SetResult();

        await Wait.Until(() => TrainingFile.Read(Folder).Trainings.Single().Added.Count == 1, "the note");
        Do(cut, () => { });
        cut.Markup.Should().NotContain("Robot_V1");
    }

    [Fact]
    public void WhatIsFinishedMeanwhile_IsThere_WhenAskedAgain()
    {
        Directory.Delete(_output, recursive: true);
        var cut = OpenDialog();
        MadeLora.Save(_output, "Robot_V1");

        Press(cut, "Look again");

        cut.WaitForAssertion(() => Steps(cut).Should().Equal("Last step *"), PatientWaits.Guard);
    }
}
