using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Training;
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

    // The file has the step behind the name, and a path has an end.
    [Fact]
    public void ANameThatIsTooLongWithItsStep_IsSaid()
    {
        var cut = OpenDialog();
        Do(cut, () => cut.FindAll(".td-step input[type=radio]")[1].Change("on"));
        var longest = new string('x', 100);
        DatasetNames.WhyNot(longest, []).Should().BeNull();

        Do(cut, () => cut.Find(".td-lora").Input(longest));

        Text(cut.Find(".dlg-error")).Should().StartWith("A name");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    // Another window's LoRA is being added, so this one waits.
    private async Task<(IRenderedComponent<IComponent> Cut, TaskCompletionSource Other)> WaitingAsync()
    {
        var cut = OpenDialog();
        var gate = new TaskCompletionSource();
        Loras.BeforeOwn = gate.Task;
        var output = Path.Combine(Fixture.Other, "other");
        var other = new HomeOrder(Folder, new StartedTraining("other", "other", DateTime.UtcNow, "old", output), new SavedStep(1, [MadeLora.Save(output, "other")], []), null, "other", "", "Flux.1 D", _loras, false, false);
        _ = Services.GetRequiredService<TrainedLoras>().AddAsync(other, null);
        await Wait.Until(() => Loras.Own.Count == 1, "the other one to be at the library");
        cut.Find(".dlg-go").Click();
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("Copying"), PatientWaits.Guard);
        return (cut, gate);
    }

    [Fact]
    public async Task Cancel_StopsIt_AndClosesTheDialog()
    {
        var (cut, other) = await WaitingAsync();

        Press(cut, "Cancel");
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
        other.SetResult();

        await Wait.Until(() => Directory.GetFiles(_loras).Length == 1 && TrainingFile.Read(Folder).Trainings.All(t => t.Added.Count == 0), "the other one to be done");
        Loras.Own.Should().ContainSingle().Which.Name.Should().Be("other");
    }

    [Fact]
    public async Task WhoLeavesThePage_StopsItToo()
    {
        var (cut, other) = await WaitingAsync();

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=images"));
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
        other.SetResult();

        // The next one gets its turn only when that one is over.
        await Services.GetRequiredService<TrainedLoras>().AddAsync(new HomeOrder(Folder, new StartedTraining("x", "x", DateTime.UtcNow, "old", _output), new SavedStep(1, [MadeLora.Save(_output, "x")], []), null, "x", "", "Flux.1 D", _loras, false, false), null);
        Loras.Own.Select(l => l.Name).Should().Equal("other", "x");
    }

    // Only one half of the model was trained, and the job says so.
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, null, false)]
    public void ATrainingOfOneHalf_CanBeAdded(bool? high, bool? low, bool isThere)
    {
        Directory.Delete(_output, recursive: true);
        MadeLora.Save(_output, "Robot_V1_high_noise");
        var config = FluxJob();
        var kwargs = new JsonObject();
        if (high is not null) kwargs["train_high_noise"] = high;
        if (low is not null) kwargs["train_low_noise"] = low;
        var model = config["config"]!["process"]![0]!["model"]!;
        (model["arch"], model["model_kwargs"]) = ("wan22_14b:t2v", kwargs);
        Job(ToolkitStatus.Completed, config);

        var cut = OpenDialog();

        cut.FindAll(".td-step").Count.Should().Be(isThere ? 1 : 0);
        if (!isThere) Text(cut.Find(".dlg-error")).Should().StartWith("AI-Toolkit saves two files");
    }

    [Fact]
    public void AFolderThatCannotBeRead_IsInTheLog()
    {
        TrainingFile.Remove(Folder, "new");
        TrainingFile.Add(Folder, new StartedTraining("new", "Robot_V1", DateTime.UtcNow, "old", "\0"));

        var cut = OpenDialog();

        Text(cut.Find(".dlg-error")).Should().StartWith("The folder of the training cannot be read right now");
        DialogLog.Line("What a training has saved cannot be read").Detail.Should().Contain("Robot_V1");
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

    // Review round 2: the click came too late, the library refused, and from then on the dialog closed itself without a word.
    [Fact]
    public async Task AfterACancelThatCameTooLate_TheNextAddWorks()
    {
        var cut = OpenDialog();
        var gate = new TaskCompletionSource();
        Loras.OnOwn = () => gate.Task.Wait();
        Loras.AddError = new InvalidOperationException("locked");
        cut.Find(".dlg-go").Click();
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("Copying"), PatientWaits.Guard);
        await Wait.Until(() => Directory.GetFiles(_loras, "*.safetensors", SearchOption.AllDirectories).Length == 1, "the copy");
        Press(cut, "Cancel");
        gate.SetResult();
        cut.WaitForAssertion(() => Text(cut.Find(".dlg-error")).Should().StartWith("Studio's library could not take the LoRA"), PatientWaits.Guard);

        Loras.AddError = null;
        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("Robot_V1, Last step is in your LoRAs."), PatientWaits.Guard);
    }

    // Each of its files ends in another way than the name that was asked for.
    [Fact]
    public void APair_HasTheNameItWasPromised()
    {
        foreach (var file in Directory.GetFiles(_output, "*.safetensors")) File.Delete(file);
        foreach (var half in new[] { "high", "low" }) MadeLora.Save(_output, $"Robot_V1_000002500_{half}_noise");
        var cut = OpenDialog();

        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("Robot_V1, Step 2,500 is in your LoRAs."), PatientWaits.Guard);
    }

    // The dialog had promised the other name.
    [Fact]
    public void WhenAnotherFileHasTheName_TheNewOneIsSaid()
    {
        Directory.CreateDirectory(Path.Combine(_loras, "Flux.1 D"));
        File.WriteAllText(Path.Combine(_loras, "Flux.1 D", "Robot_V1.safetensors"), "somebody's");
        var cut = OpenDialog();

        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("Robot_V1, Last step is in your LoRAs, as Robot_V1_2.safetensors: its name was taken."), PatientWaits.Guard);
    }

    [Fact]
    public void WhatWentWrongAfterIt_IsSaidOnThePage()
    {
        foreach (var picture in Directory.GetFiles(Path.Combine(_output, "samples"))) File.WriteAllText(picture, "no picture");
        var cut = OpenDialog();

        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => Text(cut.Find(".tr-problem")).Should().Be("The LoRA was added without its picture. The Console says why."), PatientWaits.Guard);
        cut.FindAll(".dlg, .toast").Should().BeEmpty();
    }

    // The note is in use at that moment: the list is not empty for that.
    [Fact]
    public async Task ANoteThatCannotBeReadRightNow_LeavesTheListAsItIs()
    {
        var cut = OpenDialog();
        var gate = new TaskCompletionSource();
        Loras.BeforeOwn = gate.Task;
        cut.Find(".dlg-go").Click();
        await Wait.Until(() => Loras.Own.Count == 1, "the library to be asked");
        using (File.Open(Path.Combine(Folder, TrainingFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            gate.SetResult();
            cut.WaitForAssertion(() => Text(cut.Find(".tr-problem")).Should().StartWith("The LoRA was added, but its dataset does not know it"), PatientWaits.Guard);
        }

        cut.FindAll(".tr-row").Should().ContainSingle();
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
