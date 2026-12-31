using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Components.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Layout;

/// <summary>The footer's cell for the trainings (#151): how they are, on every page.</summary>
public class TrainingFooterCellTests : DatasetPagesContext
{
    private static Watched One(ToolkitStatus? status, int step = 0, string id = "1", string folder = @"X:\sets\Secret\V2", int steps = 3000) =>
        new(folder, new StartedTraining(id, "Secret_V2", DateTime.UnixEpoch, "secret template", @"X:\out"),
            status is { } known ? FakeAiToolkit.Job(id, "Secret_V2", known, config: FakeAiToolkit.Config(steps: steps), step: step, info: "Secret: out of memory") : null);

    private static string Address(IServiceProvider services) => services.GetRequiredService<NavigationManager>().ToBaseRelativePath(services.GetRequiredService<NavigationManager>().Uri);

    private void Version(bool isNsfw)
    {
        Fixture.Picture(@"Secret #1\V2\a.png");
        if (isNsfw) Fixture.Settings("Secret #1", """{ "VersionNsfwFlags": { "2": true } }""");
        var dataset = Fixture.Read("Secret #1");
        dataset.Versions.Single().IsNsfw.Should().Be(isNsfw);
        Watch.Finds = folder => folder == @"X:\sets\Secret\V2" ? (dataset, dataset.Versions.Single()) : null;
    }

    [Fact]
    public void WithoutATraining_ThereIsNoCell()
    {
        Render<TrainingFooterCell>().Markup.Trim().Should().BeEmpty();
    }

    // Studio has just begun to ask, or AI-Toolkit is off since Studio was started.
    [Fact]
    public void OneNobodyHasSeenYet_SaysNothing()
    {
        Watch.Set(new WatchState([One(null)], [], true));

        Render<TrainingFooterCell>().Markup.Trim().Should().BeEmpty();
    }

    [Theory]
    [InlineData(ToolkitStatus.Queued, 0, "wait", "Training waits")]
    [InlineData(ToolkitStatus.Running, 0, "on", "Training: getting ready")]
    [InlineData(ToolkitStatus.Running, 1200, "on", "Training: step 1,200 of 3,000")]
    [InlineData(ToolkitStatus.Stopping, 1200, "wait", "Training stops…")]
    [InlineData(ToolkitStatus.Unknown, 1200, "off", "Training")]
    public void WhatIsOpen_IsSaid(ToolkitStatus status, int step, string lamp, string text)
    {
        Watch.Set(new WatchState([One(status, step)], [], false));

        var cut = Render<TrainingFooterCell>();

        cut.Find(".tr-cell").TextContent.Trim().Should().Be(text);
        cut.Find(".tr-cell .dot").ClassList.Should().Contain(lamp);
        cut.Find(".tr-cell").GetAttribute("title").Should().Be("Show the training");
    }

    // The furthest by its share, not by its steps.
    [Fact]
    public void OfSeveral_TheFurthestIsSaid()
    {
        Watch.Set(new WatchState([One(ToolkitStatus.Queued, id: "1"), One(ToolkitStatus.Running, 1500, "2", steps: 10000), One(ToolkitStatus.Running, 900, "3", steps: 1000), One(null, id: "4")], [], false));
        Render<TrainingFooterCell>().Find(".tr-cell").TextContent.Trim().Should().Be("3 trainings: step 900 of 1,000");

        Watch.Set(new WatchState([One(ToolkitStatus.Queued, id: "1"), One(ToolkitStatus.Queued, id: "2")], [], false));
        Render<TrainingFooterCell>().Find(".tr-cell").TextContent.Trim().Should().Be("2 trainings wait");
    }

    [Fact]
    public void WhileAiToolkitIsSilent_TheLastKnownStays()
    {
        Watch.Set(new WatchState([One(ToolkitStatus.Running, 1200)], [], true));

        var cell = Render<TrainingFooterCell>().Find(".tr-cell");

        cell.TextContent.Trim().Should().Be("Training: step 1,200 of 3,000");
        cell.QuerySelector(".dot")!.ClassList.Should().Contain("off");
        cell.GetAttribute("title").Should().Be("AI-Toolkit does not answer. This is how it was when Studio last asked.");
    }

    [Theory]
    [InlineData(ToolkitStatus.Completed, "on", "Training finished")]
    [InlineData(ToolkitStatus.Error, "bad", "Training failed")]
    public void AnEnd_ComesFirst_AndAClickLeadsToIt(ToolkitStatus status, string lamp, string text)
    {
        Version(isNsfw: false);
        Watch.Set(new WatchState([One(ToolkitStatus.Running, 5, "2", @"X:\sets\Other\V1")], [One(status, 3000)], false));
        var cut = Render<TrainingFooterCell>();
        cut.Find(".tr-cell").TextContent.Trim().Should().Be(text);
        cut.Find(".tr-cell .dot").ClassList.Should().Contain(lamp);

        cut.Find(".tr-cell").Click();

        Watch.Calls.Should().BeEmpty("its Train step says it, and takes it away when it has");
        Address(Services).Should().Be("datasets/Secret%20%231?v=2&step=train");
    }

    [Fact]
    public void WhenTheUserComesBack_ItIsAskedAgain()
    {
        var cut = Render<TrainingFooterCell>();
        var focus = Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>();

        focus.RaiseReturned();
        Watch.Calls.Should().Equal("again");

        cut.Instance.Dispose();
        focus.RaiseReturned();
        Watch.Calls.Should().Equal("again");
    }

    // The failed one is the one to look at.
    [Fact]
    public void OfSeveralEnds_AFailedOneIsSaidFirst()
    {
        Watch.Set(new WatchState([], [One(ToolkitStatus.Completed, 3000, "1", @"X:\sets\Other\V1"), One(ToolkitStatus.Error, 10, "2")], false));
        var cut = Render<TrainingFooterCell>();
        cut.Find(".tr-cell").TextContent.Trim().Should().Be("Training failed");

        cut.Find(".tr-cell").Click();

        cut.Find(".tr-cell").TextContent.Trim().Should().Be("Training finished");
    }

    [Fact]
    public void AClickOnOneThatRuns_OpensItsTrainStep_AndTakesNothingAway()
    {
        Version(isNsfw: false);
        Watch.Set(new WatchState([One(ToolkitStatus.Running, 5)], [], false));

        Render<TrainingFooterCell>().Find(".tr-cell").Click();

        Address(Services).Should().Be("datasets/Secret%20%231?v=2&step=train");
        Watch.Calls.Should().BeEmpty();
    }

    // That page hides the version and counts it. The same for one that was deleted or renamed meanwhile.
    [Theory]
    [InlineData(true, ContentMode.Sfw, "datasets")]
    [InlineData(true, ContentMode.Nsfw, "datasets/Secret%20%231?v=2&step=train")]
    [InlineData(false, ContentMode.Sfw, "datasets/Secret%20%231?v=2&step=train")]
    [InlineData(null, ContentMode.Nsfw, "datasets")]
    public void WhereAClickLeads_FollowsTheMode_AtThatMoment(bool? isNsfw, ContentMode mode, string address)
    {
        if (isNsfw is { } nsfw) Version(nsfw);
        Mode.Mode = mode == ContentMode.Sfw ? ContentMode.Nsfw : ContentMode.Sfw;
        Watch.Set(new WatchState([], [One(ToolkitStatus.Completed, 3000)], false));
        var cut = Render<TrainingFooterCell>();
        Mode.Mode = mode;

        cut.Find(".tr-cell").Click();

        Address(Services).Should().Be(address);
        Watch.Calls.Should().HaveCount(address == "datasets" ? 1 : 0, "what no page can show would be said for ever");
    }

    [Theory]
    [InlineData(ContentMode.Sfw)]
    [InlineData(ContentMode.Nsfw)]
    public void NothingIsNamed_InEitherMode(ContentMode mode)
    {
        Version(isNsfw: true);
        Mode.Mode = mode;
        var cut = Render<TrainingFooterCell>();
        foreach (var status in Enum.GetValues<ToolkitStatus>())
        {
            Watch.Set(status is ToolkitStatus.Completed or ToolkitStatus.Error ? new WatchState([], [One(status, 9)], false) : new WatchState([One(status, 9)], [], false));
            cut.WaitForAssertion(() => cut.Markup.Should().Contain("tr-cell").And.NotContainEquivalentOf("secret"), PatientWaits.Guard);
        }
    }

    [Fact]
    public void ItFollowsTheWatch_AndLetsGoOfIt()
    {
        var cut = Render<TrainingFooterCell>();
        Watch.Set(new WatchState([One(ToolkitStatus.Running, 5)], [], false));
        cut.WaitForAssertion(() => cut.Find(".tr-cell").TextContent.Trim().Should().Be("Training: step 5 of 3,000"), PatientWaits.Guard);

        cut.Instance.Dispose();

        Watch.Listeners.Should().Be(0);
    }
}
