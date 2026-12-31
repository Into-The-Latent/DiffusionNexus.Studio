using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Electron.Services.Installs;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;

/// <summary>The Installer Manager's Installations tab (#166).</summary>
public sealed class InstallationsPageTests : InstallationsContext
{
    private IRenderedComponent<InstallationsPage> Page()
    {
        // The page looks by itself, but shows what is known until it is done.
        Sut.LookAsync().GetAwaiter().GetResult();
        var cut = Render<InstallationsPage>();
        cut.WaitForState(() => cut.FindAll(".im-loading").Count == 0, PatientWaits.Guard);
        return cut;
    }

    private static IElement Row(IRenderedComponent<InstallationsPage> cut, string id) => cut.Find($".in-row[data-id='{id}']");

    private static string[] Buttons(IRenderedComponent<InstallationsPage> cut, string id) => [.. Row(cut, id).QuerySelectorAll("button").Select(b => b.TextContent.Trim())];

    private static string Badge(IRenderedComponent<InstallationsPage> cut, string id) => Row(cut, id).QuerySelector(".im-badge")!.TextContent;

    private async Task Menu(IRenderedComponent<InstallationsPage> cut, string id, string? choose = null)
    {
        await Click(cut, "⋯", $".in-row[data-id='{id}']");
        if (choose is not null) await Click(cut, choose, ".pop");
    }

    [Fact]
    public void WithoutAny_ItSaysWhatToDo()
    {
        var cut = Page();
        cut.Find(".im-tabs a.on").TextContent.Should().Be("Installations");
        cut.Find(".im-empty").TextContent.Should().StartWith("No programs yet.");
        cut.FindAll(".in-old").Should().BeEmpty();
    }

    [Fact]
    public async Task ARow_SaysWhatItIs_AndFollowsTheProgram()
    {
        var id = await AddToolkit();
        var cut = Page();
        Row(cut, id).TextContent.Should().Contain("Trainer").And.Contain("Trains LoRAs").And.Contain("For training").And.Contain(Path.Combine(Root, "Trainer"));
        (Badge(cut, id), string.Join("|", Buttons(cut, id))).Should().Be(("Not running", "Start|⋯"));

        await Click(cut, "Start");
        cut.WaitForAssertion(() => Badge(cut, id).Should().Be("Starting"), PatientWaits.Guard);
        Buttons(cut, id).Should().Equal("Show what it writes", "Stop", "⋯");
        Row(cut, id).TextContent.Should().Contain("AI-Toolkit builds its page first, which can take a few minutes.");

        Pages.Answering.Add(ToolkitPage);
        await Later(1);
        cut.WaitForAssertion(() => Badge(cut, id).Should().Be("Running"), PatientWaits.Guard);
        Buttons(cut, id).Should().Equal("Open", "Show what it writes", "Stop", "⋯");
        Row(cut, id).TextContent.Should().Contain(ToolkitPage);
        await Click(cut, "Open");
        Desktop.OpenedLocalPages.Should().Equal(ToolkitPage);
    }

    // One that takes its time to answer holds nobody up.
    [Fact]
    public async Task WhatIsKnown_IsThereAtOnce_WhileItLooksAgain()
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        var answer = new TaskCompletionSource();
        Pages.Until = answer.Task;
        var cut = Render<InstallationsPage>();
        cut.FindAll(".im-loading").Should().BeEmpty();
        Badge(cut, id).Should().Be("Not running");

        Pages.Answering.Add(ToolkitPage);
        answer.SetResult();
        cut.WaitForAssertion(() => Badge(cut, id).Should().Be("Running"), PatientWaits.Guard);
    }

    // "Stop" appears where "Start" was.
    [Fact]
    public async Task ADoubleClickOnStart_DoesNotStopItAgain()
    {
        var id = await AddToolkit();
        var cut = Page();
        await Click(cut, "Start");
        cut.WaitForAssertion(() => Badge(cut, id).Should().Be("Starting"), PatientWaits.Guard);
        await cut.InvokeAsync(() => Button(cut, "Stop").ClickAsync(new()));
        Badge(cut, id).Should().Be("Starting");
        Programs.Running.Should().Contain(id);
    }

    [Fact]
    public async Task WhyItDidNotStart_IsInItsRow_AndSoIsWhatItWrote()
    {
        var id = await AddComfy();
        var cut = Page();
        await Click(cut, "Start");
        cut.WaitForAssertion(() => Badge(cut, id).Should().Be("Starting"), PatientWaits.Guard);
        Programs.Running.Clear();
        await Later(5);

        cut.WaitForAssertion(() => Row(cut, id).TextContent.Should().Contain("It ended before its page was there."), PatientWaits.Guard);
        Buttons(cut, id).Should().Equal("Show what it wrote", "Start", "⋯");
        await Click(cut, "Show what it wrote");
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith($"installer-manager/programs/{id}");
    }

    [Theory]
    [InlineData(true, "A training is running in it, and ends with it.")]
    [InlineData(null, "It does not say whether a training is running in it. One that does ends with it.")]
    public async Task AStopThatEndsATraining_IsAskedFirst(bool? trains, string sentence)
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        Pages.Answering.Add(ToolkitPage);
        if (trains == true) Toolkit.Jobs.Add(FakeAiToolkit.Job("r", "secret_name", ToolkitStatus.Running));
        else Toolkit.Before = _ => throw new ToolkitException(ToolkitProblem.NotThere, "no");
        var cut = Page();

        await Click(cut, "Stop");
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain(sentence), PatientWaits.Guard);
        cut.Find(".dlg").TextContent.Should().NotContain("secret_name");
        await Click(cut, "Cancel", ".dlg");
        Programs.Running.Should().Contain(id);

        await Click(cut, "Stop");
        cut.WaitForElement(".dlg", PatientWaits.Guard);
        await Click(cut, "Stop it", ".dlg");
        cut.WaitForAssertion(() => Badge(cut, id).Should().Be("Not running"), PatientWaits.Guard);
        Programs.Running.Should().BeEmpty();
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    // Studio was started anew while it trains, and it is too busy to answer: it looks as if it were still starting.
    [Fact]
    public async Task AStopOfOneFromAnEarlierStudio_IsAsked_AlsoWhileItsPageDoesNotAnswer()
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        Toolkit.Before = _ => throw new ToolkitException(ToolkitProblem.NotThere, "no");
        var cut = Page();
        Badge(cut, id).Should().Be("Starting");
        await Click(cut, "Stop");
        cut.Find(".dlg").TextContent.Should().Contain("It does not say whether a training is running in it.");
        Programs.Running.Should().ContainSingle();
    }

    // One that trains is too busy to answer at once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhileItIsAskedWhetherItTrains_TheRowSaysSo_AndAQuestionComesOnlyWhileItRuns(bool stillRuns)
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        var answer = new TaskCompletionSource();
        Toolkit.Until = answer.Task;
        Toolkit.Before = _ => throw new ToolkitException(ToolkitProblem.NotThere, "no");
        var cut = Page();
        var stop = Click(cut, "Stop");
        cut.WaitForAssertion(() => Row(cut, id).QuerySelector(".im-message")!.TextContent.Should().Be("Asking it whether a training is running…"), PatientWaits.Guard);
        Button(cut, "Stop").HasAttribute("disabled").Should().BeTrue();

        if (!stillRuns)
        {
            Programs.Running.Clear();
            await Sut.LookAsync();
        }

        answer.SetResult();
        await stop;
        cut.FindAll(".dlg").Should().HaveCount(stillRuns ? 1 : 0);
        Row(cut, id).QuerySelector(".im-message")!.TextContent.Should().NotContain("Asking");
    }

    [Fact]
    public async Task WhyItCannotBeStarted_IsSaid_AlsoWhenItHasEndedBefore()
    {
        var (first, second) = (await AddToolkit("A"), await AddToolkit("B"));
        await Sut.StartAsync(first);
        Programs.Running.Clear();
        await Sut.LookAsync();
        await Sut.StartAsync(second);
        var cut = Page();
        cut.Find($"[data-id='{first}'] .im-message").TextContent.Should().Be("It ended before its page was there. Another AI-Toolkit is running, and both use the same address.");
    }

    // The old app's folders may lie on a drive that is away.
    [Fact]
    public async Task TheList_DoesNotWaitForTheOldAppsFolders()
    {
        await AddComfy();
        var found = new TaskCompletionSource();
        Old.Until = found.Task;
        Old.Found.Add(new OldInstallation(new("", "Old Comfy", Folder("OC", "run.bat"), InstallationKind.ComfyUi, "run.bat")));
        var cut = Render<InstallationsPage>();
        cut.FindAll(".in-row").Should().BeEmpty();
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.FindAll(".in-row").Should().ContainSingle(), PatientWaits.Guard);

        found.SetResult();
        cut.WaitForAssertion(() => cut.FindAll(".in-old").Should().ContainSingle(), PatientWaits.Guard);

        // It has pushed the row down under the mouse.
        await cut.InvokeAsync(() => Button(cut, "Start").ClickAsync(new()));
        await cut.InvokeAsync(() => Button(cut, "No, thanks").ClickAsync(new()));
        (Programs.Starts.Count, Old.Settled).Should().Be((0, 0));
        await Click(cut, "Start");
        Programs.Starts.Should().ContainSingle();
    }

    [Fact]
    public async Task TakingOver_KeepsTheOneForTraining_AndSaysWhatIsLeftToDo()
    {
        var mine = await AddToolkit();
        Old.Found.Add(new OldInstallation(new("", "Old Trainer", ToolkitFolder("OT"), InstallationKind.AiToolkit, null, true)));
        Old.Found.Add(new OldInstallation(new("", "Old Comfy", Folder("OC", "alpha.bat", "beta.bat"), InstallationKind.ComfyUi, null), IsWithoutScript: true));
        var cut = Page();
        cut.Find(".in-unsure").TextContent.Should().Contain("Studio cannot tell what starts Old Comfy: you say so afterwards.");
        await Click(cut, "Take them over");
        cut.WaitForAssertion(() => cut.FindAll(".in-old").Should().BeEmpty(), PatientWaits.Guard);
        Sut.ForTraining!.Installation.Id.Should().Be(mine);
        Sut.Current.Rows.Should().HaveCount(3);
    }

    // Nobody knows what "alpha" does.
    [Fact]
    public async Task WhenNobodyCanTell_TheUserSaysWhatItIsStartedWith()
    {
        Desktop.PickedFolder = Folder("Mine", "alpha.bat", "beta.bat");
        var cut = Page();
        await Click(cut, "+ Add an installation");
        await Click(cut, "Choose…");
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("Choose what it is started with."), PatientWaits.Guard);
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll(".in-script option").Select(o => o.TextContent).Should().Equal("Choose…", "alpha.bat", "beta.bat");

        cut.Find(".in-script").Change("beta.bat");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse();
        await Click(cut, "Add");
        cut.WaitForAssertion(() => Store.Settings.Installations.Should().ContainSingle().Which.Script.Should().Be("beta.bat"), PatientWaits.Guard);
    }

    [Fact]
    public async Task AStopWithoutATraining_IsNotAsked()
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        Pages.Answering.Add(ToolkitPage);
        var cut = Page();
        await Click(cut, "Stop");
        cut.WaitForAssertion(() => Badge(cut, id).Should().Be("Not running"), PatientWaits.Guard);
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public async Task OneStartedElsewhere_CanBeOpened_AndNotStopped()
    {
        var id = await AddToolkit();
        Pages.Answering.Add(ToolkitPage);
        var cut = Page();
        cut.WaitForAssertion(() => (Badge(cut, id), string.Join("|", Buttons(cut, id))).Should().Be(("Running", "Open|⋯")), PatientWaits.Guard);
        Row(cut, id).TextContent.Should().Contain("It was started outside Studio, so it is stopped there too.");
    }

    [Fact]
    public async Task ASecondAiToolkit_SaysWhyItCannotStart_AndCanBeTheOneForTraining()
    {
        var (first, second) = (await AddToolkit("A"), await AddToolkit("B"));
        Programs.Running.Add(first);
        var cut = Page();
        Row(cut, second).QuerySelectorAll("button").First().HasAttribute("disabled").Should().BeTrue();
        Row(cut, second).TextContent.Should().Contain("Another AI-Toolkit is running").And.NotContain("For training");

        await Menu(cut, second, "Use for training");
        cut.WaitForAssertion(() => Row(cut, second).TextContent.Should().Contain("For training"), PatientWaits.Guard);
        Row(cut, first).TextContent.Should().NotContain("For training");
    }

    [Fact]
    public async Task TheMenu_OpensTheFolder_AndTakesItOffTheList_AfterAQuestion()
    {
        var id = await AddComfy();
        var cut = Page();
        await Menu(cut, id);
        cut.FindAll(".pop button").Select(b => b.TextContent).Should().Equal("Edit…", "Open folder", "Remove from the list…");
        await Click(cut, "Open folder", ".pop");
        Desktop.OpenedFolders.Should().Equal(Path.Combine(Root, "Comfy"));

        await Menu(cut, id, "Remove from the list…");
        cut.Find(".dlg").TextContent.Should().Contain("Nothing is deleted from the disk.");
        await Click(cut, "Remove", ".dlg");
        cut.WaitForElement(".im-empty", PatientWaits.Guard);
        Directory.Exists(Path.Combine(Root, "Comfy")).Should().BeTrue();
    }

    [Fact]
    public async Task WhatRuns_HasNoRemoveInItsMenu()
    {
        var id = await AddComfy();
        Programs.Running.Add(id);
        var cut = Page();
        await Menu(cut, id);
        cut.FindAll(".pop button").Select(b => b.TextContent).Should().Equal("Edit…", "Open folder");
    }

    // ---------- adding and editing ----------

    [Fact]
    public async Task AnAiToolkit_IsRecognised_AndAddedAsProposed()
    {
        Desktop.PickedFolder = ToolkitFolder();
        var cut = Page();
        await Click(cut, "+ Add an installation");
        Button(cut, "Add", ".dlg").HasAttribute("disabled").Should().BeTrue("there is no folder yet");
        await Click(cut, "Choose…", ".dlg");

        cut.WaitForAssertion(() => cut.Find(".in-known").TextContent.Should().Be("✓ This is an AI-Toolkit."), PatientWaits.Guard);
        cut.Find(".in-name").GetAttribute("value").Should().Be("AI-Toolkit");
        cut.FindAll(".in-script option").Select(o => o.TextContent).Should().Equal("Studio starts it directly (no extra windows)", "Start-AI-Toolkit.bat");
        cut.Find(".dlg").TextContent.Should().Contain("Not offered: F-This-Noise.bat, because it ends every Node program on this PC.");
        cut.FindAll(".in-pictures").Should().BeEmpty("it has no folder for pictures yet");
        await Click(cut, "Add", ".dlg");

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
        Sut.Current.Rows.Single().Installation.Should().BeEquivalentTo(new { Name = "AI-Toolkit", Kind = InstallationKind.AiToolkit, Script = (string?)null, IsForTraining = true });
    }

    [Fact]
    public async Task AComfyUi_IsStartedWithItsScript_AndItsPicturesAreOffered()
    {
        await AddToolkit();
        var cut = Page();
        await Click(cut, "+ Add an installation");
        cut.Find(".in-folder").Change(Folder("C", "run_nvidia_gpu.bat", "run_cpu.bat", "update.bat", @"ComfyUI\output\x.png", @"python_embeded\python.exe"));

        cut.WaitForAssertion(() => cut.Find(".in-known").TextContent.Should().Be("✓ This is a ComfyUI."), PatientWaits.Guard);
        cut.FindAll(".in-script option").Select(o => o.TextContent).Should().Equal("run_nvidia_gpu.bat", "run_cpu.bat");
        cut.FindAll(".in-training").Should().BeEmpty();
        cut.Find(".in-pictures input").Change(true);
        cut.Find(".in-script").Change("run_cpu.bat");
        cut.Find(".in-name").Change("My Comfy");
        await Click(cut, "Add", ".dlg");

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
        Sut.Current.Rows[^1].Installation.Should().BeEquivalentTo(new { Name = "My Comfy", Kind = InstallationKind.ComfyUi, Script = "run_cpu.bat" });
        Store.Settings.Imported.GalleryFolders!.Single().Path.Should().EndWith(@"C\ComfyUI\output");
    }

    [Theory]
    [InlineData("Empty", "Studio finds nothing in it that starts a program.")]
    [InlineData("Gone", "This folder is not there.")]
    public async Task AFolderThatStartsNothing_CannotBeAdded(string name, string sentence)
    {
        Folder("Empty", "readme.txt");
        var cut = Page();
        await Click(cut, "+ Add an installation");
        cut.Find(".in-folder").Change(Path.Combine(Root, name));
        cut.WaitForAssertion(() => cut.Find(".dlg-sum.warn").TextContent.Should().Be(sentence), PatientWaits.Guard);
        Button(cut, "Add", ".dlg").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public async Task OneThatStudioDoesNotKnow_CanBeAddedAllTheSame()
    {
        var cut = Page();
        await Click(cut, "+ Add an installation");
        cut.Find(".in-folder").Change(Folder("Own", "go.bat"));
        cut.WaitForAssertion(() => cut.Find(".in-known").TextContent.Should().Be("Studio does not know this program. It can start and stop it all the same."), PatientWaits.Guard);
        cut.Find(".in-name").GetAttribute("value").Should().Be("Own");
        await Click(cut, "Add", ".dlg");
        cut.WaitForAssertion(() => Sut.Current.Rows.Should().ContainSingle().Which.Installation.Script.Should().Be("go.bat"), PatientWaits.Guard);
    }

    [Fact]
    public async Task WhyItWasNotAdded_IsSaidInTheDialog()
    {
        await AddComfy("C");
        var cut = Page();
        await Click(cut, "+ Add an installation");
        cut.Find(".in-folder").Change(Path.Combine(Root, "C"));
        cut.WaitForElement(".in-known", PatientWaits.Guard);
        await Click(cut, "Add", ".dlg");
        cut.WaitForAssertion(() => cut.Find(".dlg-error").TextContent.Should().Be("This folder is already in the list."), PatientWaits.Guard);
    }

    [Fact]
    public async Task AnEdit_KeepsWhatIsThere_AlsoAScriptThatIsGone()
    {
        var id = await AddComfy();
        File.Move(Path.Combine(Root, "Comfy", "run.bat"), Path.Combine(Root, "Comfy", "new.bat"));
        var cut = Page();
        await Menu(cut, id, "Edit…");
        cut.WaitForAssertion(() => cut.FindAll(".in-script option").Select(o => o.TextContent).Should().Equal("run.bat (not there any more)", "new.bat"), PatientWaits.Guard);
        cut.Find(".in-folder").HasAttribute("readonly").Should().BeTrue();
        cut.Find(".in-name").Change("Renamed");
        cut.Find(".in-script").Change("new.bat");
        await Click(cut, "Save", ".dlg");
        cut.WaitForAssertion(() => Row(cut, id).TextContent.Should().Contain("Renamed"), PatientWaits.Guard);
        Sut.Current.Rows.Single().Installation.Script.Should().Be("new.bat");
    }

    // One the user has named himself in the settings, or that Studio would not offer.
    [Fact]
    public async Task AnEdit_DoesNotCallAScriptGone_ThatIsThere()
    {
        var id = await Sut.AddAsync(new Installation("", "Mine", Folder("Mine", "update_and_run.bat", "run.bat"), InstallationKind.Other, "update_and_run.bat"));
        var cut = Page();
        await Menu(cut, id, "Edit…");
        cut.WaitForAssertion(() => cut.FindAll(".in-script option").Select(o => o.TextContent).Should().Equal("update_and_run.bat", "run.bat"), PatientWaits.Guard);
    }

    // ---------- the old app's ----------

    [Fact]
    public async Task TheOldAppsInstallations_AreTakenOver_OrNot()
    {
        Old.Found.Add(new OldInstallation(new("", "Old Comfy", Folder("OC", "run.bat"), InstallationKind.ComfyUi, "run.bat")));
        Old.Found.Add(new OldInstallation(new("", "Old Forge", Folder("OF", "run.bat"), InstallationKind.Forge, "run.bat"), IsOtherScript: true));
        var cut = Page();
        cut.Find(".in-old").TextContent.Should().Contain("The old DiffusionNexus knows 2 installations.");
        cut.Find(".in-others").TextContent.Should().Contain("which Studio did not find: Old Forge (run.bat).");
        await Click(cut, "Take them over");
        cut.WaitForAssertion(() => cut.FindAll(".in-old").Should().BeEmpty(), PatientWaits.Guard);
        Sut.Current.Rows.Select(r => r.Installation.Name).Should().Equal("Old Comfy", "Old Forge");
        Old.Settled.Should().Be(1);
    }

    [Fact]
    public async Task NoThanks_IsForGood()
    {
        Old.Found.Add(new OldInstallation(new("", "Old Comfy", Folder("OC", "run.bat"), InstallationKind.ComfyUi, "run.bat")));
        var cut = Page();
        cut.Find(".in-old").TextContent.Should().Contain("knows 1 installation.").And.Contain("take it over");
        await Click(cut, "No, thanks");
        cut.FindAll(".in-old").Should().BeEmpty();
        (Sut.Current.Rows.Count, Old.Settled).Should().Be((0, 1));
    }

    [Fact]
    public async Task ThePage_LetsGo_WhenItIsLeft()
    {
        await AddToolkit();
        Page();
        await DisposeComponentsAsync();
        await Sut.StartAsync(Sut.Current.Rows[0].Installation.Id);
        Sut.Current.Rows[0].State.Should().Be(Electron.Services.Installs.ProgramState.Starting);
    }
}
