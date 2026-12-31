using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Shared;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>Pictures dropped on the Datasets page (#157): one dialog, and then a dataset with captions that is checked.</summary>
public class DropToDatasetTests : DatasetPagesContext
{
    private readonly string _pictures;

    public DropToDatasetTests()
    {
        TheEngine.Current = EngineStates.Ready();
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting("Say it.", 40, "blurry") };
        Fixture.Picture(@"Cat\V1\1.png");
        _pictures = Path.Combine(Fixture.Other, "Robot");
        Directory.CreateDirectory(_pictures);
        foreach (var name in new[] { "a.png", "b.png" }) File.Copy(Fixture.PathOf("Cat", "V1", "1.png"), Path.Combine(_pictures, name));
        File.WriteAllText(Path.Combine(_pictures, "a.txt"), "sks, by hand");
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    private string Address => Services.GetRequiredService<NavigationManager>().ToBaseRelativePath(Services.GetRequiredService<NavigationManager>().Uri);

    private IRenderedComponent<IComponent> Overview()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".ds-loading").Should().BeEmpty(), PatientWaits.Guard);
        return cut;
    }

    private static void Drop(IRenderedComponent<IComponent> cut, params string[] paths) =>
        cut.InvokeAsync(() => cut.FindComponents<DropArea>()[0].Instance.Dropped(paths, last: true)).GetAwaiter().GetResult();

    private static void Press(IRenderedComponent<IComponent> cut, string text) => Do(cut, () => cut.FindAll(".dlg button").Single(b => b.TextContent.Trim() == text).Click());

    private async Task<IRenderedComponent<IComponent>> CreateAsync(Action<IRenderedComponent<IComponent>>? before = null)
    {
        var cut = Overview();
        Drop(cut, _pictures);
        before?.Invoke(cut);
        Press(cut, "Create");
        await Wait.Until(() => Address.StartsWith("datasets/", StringComparison.Ordinal), "the new dataset to be opened");
        return cut;
    }

    private static CaptionRun Ended(CaptionOrder order, CaptionRunEnd end) => EngineStates.Run(order, end) with { Id = 1 };

    [Fact]
    public async Task ADroppedFolder_BecomesADataset_WithCaptions_ThatIsChecked()
    {
        var cut = await CreateAsync(c =>
        {
            c.Find(".dlg input[type=text]").GetAttribute("value").Should().Be("Robot");
            c.Find(".nd-dropped").TextContent.Trim().Should().Be("The pictures of Robot go into it. The originals stay where they are.");
            Do(c, () => c.Find(".nd-trigger").Change(" sks "));
        });

        Address.Should().Be("datasets/Robot?v=1&step=captions");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        var order = Writer.Orders[0];
        order.Targets.Select(t => t.Media.Name).Should().Equal("b.png");
        order.Wish.Should().Be(new CaptionWish("Say it.", "sks", 40, "blurry"));
        File.ReadAllText(Path.Combine(Folder, "a.txt")).Should().Be("sks, by hand");
        Directory.GetFiles(_pictures).Should().HaveCount(3);
        Checks.Started.Should().BeEmpty("the captions are not written yet");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);

        Writer.Current = Ended(order, CaptionRunEnd.Done);

        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle().Which.Folder.Should().Be(Folder), PatientWaits.Guard);
        Checks.WithTagger.Should().Equal(true);
        Address.Should().EndWith("step=captions", "the user may be typing there");

        // A later run is the user's own.
        Checks.End(null);
        Writer.Current = Ended(order, CaptionRunEnd.Done) with { Id = 2 };
        await cut.InvokeAsync(() => { });
        Checks.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task TheTaggerIsNotDownloadedUnasked()
    {
        Checks.Bytes = 361_000_000;
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);

        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Done);

        cut.WaitForAssertion(() => Checks.WithTagger.Should().Equal(false), PatientWaits.Guard);
    }

    [Fact]
    public async Task WhenTheUserStopsTheCaptions_NothingIsChecked()
    {
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);

        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Stopped);

        await cut.InvokeAsync(() => { });
        Checks.Started.Should().BeEmpty();
    }

    [Fact]
    public async Task WithACaptionForEachPicture_ItIsCheckedAtOnce()
    {
        File.WriteAllText(Path.Combine(_pictures, "b.txt"), "sks, too");

        var cut = await CreateAsync();

        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("captions", 0, 0, "images")]
    [InlineData("check", 1, 0, "captions")]
    public async Task WhatIsNotTicked_IsNotDone(string untick, int orders, int checks, string step)
    {
        var cut = await CreateAsync(c =>
        {
            Do(c, () => c.Find($".dlg input[data-opt={untick}]").Change(false));
            c.FindAll(".dlg input[data-opt=check]").Should().HaveCount(untick == "check" ? 1 : 0, "without captions there is nothing to wait for");
        });
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);
        cut.WaitForAssertion(() => Writer.Orders.Should().HaveCount(orders), PatientWaits.Guard);

        if (orders > 0) Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Done);

        await cut.InvokeAsync(() => { });
        Checks.Started.Should().HaveCount(checks);
        Address.Should().EndWith("step=" + step);
    }

    // A full card is asked about as ever, and a "no" there is no yes to the rest.
    [Fact]
    public async Task AFullCard_IsAQuestion_AndTheCheckWaitsForItsCaptions()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(11 * EngineStates.GB, new CardMemory(3 * EngineStates.GB, [])));

        var cut = await CreateAsync();

        cut.WaitForAssertion(() => cut.FindComponents<Electron.Components.Engine.CardIsFullDialog>().Should().ContainSingle(), PatientWaits.Guard);
        Writer.Orders.Should().BeEmpty();
        Checks.Started.Should().BeEmpty();
    }

    [Theory]
    [InlineData(EngineStage.None, "The engine is not set up, so no captions are written. The Captions step leads on from there.")]
    [InlineData(EngineStage.Ready, "Studio is writing captions for another dataset, so none are written here now.")]
    public async Task WhenNothingCanBeWritten_TheDialogSaysWhy_AndTheCaptionsStepLeadsOn(EngineStage stage, string why)
    {
        if (stage == EngineStage.None) TheEngine.Current = EngineStates.None;
        else Writer.Current = EngineStates.Run(new CaptionOrder("Cat", Fixture.Read("Cat").Versions[0], [], new CaptionWish("x", "", null, "")), CaptionRunEnd.None);

        var cut = await CreateAsync(c =>
        {
            c.Find(".nd-no-captions").TextContent.Trim().Should().Be(why);
            c.FindAll(".dlg input[data-opt=captions]").Should().BeEmpty();
        });

        Address.Should().EndWith("step=captions");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);
        Writer.Orders.Should().BeEmpty();
        Checks.Started.Should().BeEmpty();
    }

    // Turned off, or busy with something else, while the files were on their way.
    [Fact]
    public async Task WhenTheEngineIsGoneByThen_ThatIsSaid()
    {
        Mode.Mode = ContentMode.Sfw;
        var cut = await CreateAsync(c => Do(c, () => c.Find(".dlg input[data-opt=nsfw]").Change(true)));
        cut.WaitForAssertion(() => cut.FindAll(".ds-surface-title").Should().NotBeEmpty(), PatientWaits.Guard);
        TheEngine.Current = EngineStates.None;

        Do(cut, () => Mode.SetModeAsync(ContentMode.Nsfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Trim().Should().Be("2 added · no captions: the engine cannot write right now"), PatientWaits.Guard);
        (Writer.Orders.Count, Checks.Started.Count).Should().Be((0, 0));
    }

    [Fact]
    public void ATrainingThatRuns_IsSaid()
    {
        Watch.Set(new WatchState([new Watched(@"X:\other", new StartedTraining("1", "secret", DateTime.UtcNow, "", ""), FakeAiToolkit.Job("1", "secret", ToolkitStatus.Running))], [], false));
        var cut = Overview();

        Drop(cut, _pictures);

        cut.FindAll(".dlg .tr-runs").Should().ContainSingle();
        Do(cut, () => cut.Find(".dlg input[data-opt=captions]").Change(false));
        cut.FindAll(".dlg .tr-runs").Should().BeEmpty();
    }

    [Fact]
    public void Cancel_LeavesNothing()
    {
        var cut = Overview();
        Drop(cut, _pictures);

        Press(cut, "Cancel");

        cut.FindAll(".dlg").Should().BeEmpty();
        Directory.Exists(Fixture.PathOf("Robot")).Should().BeFalse();
    }

    // It is there and empty, and the page says why.
    [Fact]
    public async Task WhenThereIsNothingToAdd_NothingIsWritten()
    {
        foreach (var file in Directory.GetFiles(_pictures)) File.Delete(file);
        File.WriteAllText(Path.Combine(_pictures, "notes.md"), "x");

        var cut = await CreateAsync();

        Address.Should().Be("datasets/Robot?v=1&step=images");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("Nothing to add"), PatientWaits.Guard);
        Writer.Calls.Should().BeEmpty();
        Checks.Started.Should().BeEmpty();
    }

    // SFW mode hides what the user has just marked. What was asked for is done when he looks at it.
    [Fact]
    public async Task AnNsfwSet_InSfwMode_WaitsUntilItIsShown()
    {
        Mode.Mode = ContentMode.Sfw;

        var cut = await CreateAsync(c => Do(c, () => c.Find(".dlg input[data-opt=nsfw]").Change(true)));
        cut.WaitForAssertion(() => cut.Find(".ds-surface-title").TextContent.Should().Contain("hidden by SFW mode"), PatientWaits.Guard);
        Writer.Orders.Should().BeEmpty();

        Do(cut, () => Mode.SetModeAsync(ContentMode.Nsfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
    }

    [Fact]
    public void SingleFiles_ProposeNoName_AndASecondDropChangesNothing()
    {
        var cut = Overview();

        Drop(cut, Path.Combine(_pictures, "a.png"), Path.Combine(_pictures, "b.png"));

        cut.Find(".dlg input[type=text]").GetAttribute("value").Should().BeEmpty();
        cut.Find(".nd-dropped").TextContent.Trim().Should().Be("The 2 files you dropped go into it. The originals stay where they are.");
        Drop(cut, _pictures);
        cut.Find(".nd-dropped").TextContent.Should().Contain("2 files");
    }

    [Fact]
    public void WithoutAFolderForDatasets_ADropSaysWhatIsMissing()
    {
        Settings.Settings = Settings.Settings with { Imported = Settings.Settings.Imported with { DatasetStoragePath = null } };
        var cut = Overview();

        Drop(cut, _pictures);

        cut.FindAll(".dlg").Should().BeEmpty();
        cut.Find(".ds-error").TextContent.Should().Be("Choose the folder your datasets are in first. Then drop the pictures again.");
    }
}
