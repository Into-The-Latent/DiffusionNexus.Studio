using Bunit;
using DiffusionNexus.Studio.Electron.Components.Engine;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Engine;

/// <summary>The bar above the captions (#117): how far a run is, and what became of it.</summary>
public class CaptionRunBarTests : EngineContext
{
    private readonly List<string> _pressed = [];

    private IRenderedComponent<CaptionRunBar> Bar(CaptionRun run) => Render<CaptionRunBar>(p => p
        .Add(b => b.Run, run).Add(b => b.OnStop, () => _pressed.Add("stop")).Add(b => b.OnShow, () => _pressed.Add("show"))
        .Add(b => b.OnTakeBack, () => _pressed.Add("back")).Add(b => b.OnClose, () => _pressed.Add("close")));

    private static CaptionRun Ended(CaptionRunEnd end, int count, params CaptionStep[] steps)
    {
        var run = EngineStates.Run(0, count, end, took: TimeSpan.FromSeconds(56));
        return run with
        {
            Entries = [.. run.Entries.Select((e, i) => e with { Step = i < steps.Length ? steps[i] : CaptionStep.Waiting, Text = i < steps.Length && steps[i] == CaptionStep.Written ? "x" : null })],
        };
    }

    [Fact]
    public void WhileItWrites_ItSaysHowFar_AndHowLongStill()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        var cut = Bar(EngineStates.Run(2, 14));
        cut.Find(".txt").TextContent.Trim().Should().Be("Writing 3 of 14");
        cut.Find(".eng-bar i").GetAttribute("style").Should().Be("width:14.3%");

        cut.Render(p => p.Add(b => b.Run, EngineStates.Run(3, 14, left: TimeSpan.FromSeconds(43.6))));
        cut.Find(".txt").TextContent.Trim().Should().Be("Writing 4 of 14 · about 44 s left");

        // The last picture took longer than the others, or its memory is just being given back.
        cut.Render(p => p.Add(b => b.Run, EngineStates.Run(13, 14, left: TimeSpan.Zero)));
        cut.Find(".txt").TextContent.Trim().Should().Be("Writing 14 of 14");

        Click(cut, "Stop");
        _pressed.Should().Equal("stop");
    }

    [Fact]
    public void WhileTheEngineStarts_ItSaysSo()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.Starting);

        Bar(EngineStates.Run(0, 14)).Find(".txt").TextContent.Trim().Should().Be("The engine starts, about 20 seconds");
    }

    [Fact]
    public void OnePicture_IsNotCounted()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);

        Bar(EngineStates.Run(0, 1)).Find(".txt").TextContent.Trim().Should().Be("Writing one caption");
    }

    [Fact]
    public void WhileItStops_TheButtonSaysSo()
    {
        var button = Bar(EngineStates.Run(2, 14, isStopping: true)).Find("button");

        button.TextContent.Trim().Should().Be("Stopping…");
        button.HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void AtTheEnd_ItCounts_AndOffersToTakeThemBack()
    {
        const CaptionStep W = CaptionStep.Written;
        var cut = Bar(Ended(CaptionRunEnd.Done, 5, W, W, CaptionStep.Failed, W, CaptionStep.Skipped));

        cut.Find(".txt").TextContent.Trim().Should().Be("3 captions written in 56 s");
        cut.Find(".bad").TextContent.Trim().Should().Be("1 did not work");
        cut.Find(".kept").TextContent.Trim().Should().Be("1 left as it is");
        Click(cut, "Show");
        Click(cut, "Take them all back");
        cut.Find("button[title='Close']").Click();
        _pressed.Should().Equal("show", "back", "close");
    }

    [Fact]
    public void AStoppedRun_SaysWhatWasWrittenAllTheSame()
    {
        var cut = Bar(Ended(CaptionRunEnd.Stopped, 5, CaptionStep.Written));

        cut.Find(".txt").TextContent.Trim().Should().Be("Stopped. 1 caption written in 56 s");
        Buttons(cut).Should().Equal("Take it back", "✕");
    }

    [Fact]
    public void ARunThatBrokeOff_SaysWhy()
    {
        var cut = Bar(Ended(CaptionRunEnd.Failed, 5) with { Problem = "The engine did not answer." });

        cut.Find("[role=alert]").TextContent.Should().Contain("The engine did not answer.").And.Contain("No caption was written");
        Buttons(cut).Should().Equal("✕");
    }

    [Fact]
    public void WhatWasTakenBack_IsNotOfferedAgain()
    {
        var run = Ended(CaptionRunEnd.Done, 2, CaptionStep.Written, CaptionStep.Written);

        var cut = Bar(run with { Entries = [.. run.Entries.Select(e => e with { IsTakenBack = true })] });

        Buttons(cut).Should().Equal("✕");
    }
}
