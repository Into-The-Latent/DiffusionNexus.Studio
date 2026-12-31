using Bunit;
using DiffusionNexus.Studio.Electron.Components.Engine;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Engine;

/// <summary>The footer's first cell (#117): what the engine does, on every page.</summary>
public class EngineFooterCellTests : EngineContext
{
    public static TheoryData<string, string, string> States => new()
    {
        { "not looked", "off", "Engine" },
        { "none", "off", "Engine: not installed" },
        { "cannot run", "off", "Engine: not possible on this PC" },
        { "installing", "wait", "Engine: installing, 4 of 7" },
        { "ending", "wait", "Engine: the installation stops…" },
        { "stopped", "bad", "Engine: the installation stopped" },
        { "gone", "bad", "Engine: its folder is not there" },
        { "off", "off", "Engine: off" },
        { "starting", "wait", "Engine: starts…" },
        { "on", "on", "Engine: on" },
        { "stopping", "wait", "Engine: stops…" },
        { "did not start", "bad", "Engine: it did not start" },
        { "no model", "bad", "Engine: its model is not there" },
        { "no card", "bad", "Engine: the graphics card does not answer" },
        { "changing", "wait", "Engine: trying another model" },
        { "changed", "off", "Engine: off" },
        { "removing", "wait", "Engine: is being removed…" },
        { "removing a stopped one", "wait", "Engine: is being removed…" },
    };

    private static EngineState StateOf(string name) => name switch
    {
        "not looked" => EngineStates.NotLooked,
        "none" => EngineStates.None,
        "cannot run" => EngineStates.CannotRun,
        "installing" => EngineStates.Installing(4),
        "ending" => EngineStates.Installing(4, isStopping: true),
        "stopped" => EngineStates.Stopped(4, "It failed."),
        "gone" => EngineStates.Gone,
        "off" => EngineStates.Ready(),
        "starting" => EngineStates.Ready(EnginePower.Starting),
        "on" => EngineStates.Ready(EnginePower.On),
        "stopping" => EngineStates.Ready(EnginePower.Stopping),
        "did not start" => EngineStates.Ready(problem: "It did not answer."),
        "no model" => EngineStates.Ready(modelIsThere: false),
        "no card" => EngineStates.NoCard,
        "changing" => EngineStates.Ready(EnginePower.On) with { ModelChange = new ModelChange("Secret", false, 0, 0) },
        "changed" => EngineStates.Ready() with { ModelChange = new ModelChange("Secret", false, 0, 0) { IsOver = true, Problem = "It failed." } },
        "removing" => EngineStates.Ready() with { IsRemoving = true },
        "removing a stopped one" => EngineStates.Stopped(4, "It failed.") with { IsRemoving = true },
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(States))]
    public void EveryState_HasItsWordsAndItsLamp(string state, string lamp, string text)
    {
        TheEngine.Current = StateOf(state);

        var cut = Render<EngineFooterCell>();

        cut.Find(".eng-cell").TextContent.Trim().Should().Be(text);
        cut.Find(".dot").ClassList.Should().Contain(lamp);
    }

    [Fact]
    public void ARun_IsCounted_AndItsDatasetNeverNamed()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        Writer.Current = EngineStates.Run(done: 0, count: 14);
        var cut = Render<EngineFooterCell>();
        cut.Find(".eng-cell").TextContent.Trim().Should().Be("Engine: writing captions, 1 of 14");

        Writer.Current = EngineStates.Run(done: 13, count: 14);
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.Find(".eng-cell").TextContent.Trim().Should().Be("Engine: writing captions, 14 of 14"));
        cut.Markup.Should().NotContain("Secret");

        Writer.Current = EngineStates.Run(done: 14, count: 14, CaptionRunEnd.Done);
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.Find(".eng-cell").TextContent.Trim().Should().Be("Engine: on"));
    }

    [Fact]
    public void AClick_LeadsToThePage()
    {
        Render<EngineFooterCell>().Find("a.eng-cell").GetAttribute("href").Should().Be("engine");
    }

    // The download of the model reports many times a second, and the footer is on every page.
    [Fact]
    public void ManyReportsAtOnce_AreDrawnOnce()
    {
        TheEngine.Current = EngineStates.Installing(6);
        var cut = Render<EngineFooterCell>();
        var before = cut.RenderCount;

        for (var i = 0; i < 50; i++) TheEngine.Current = EngineStates.Installing(6, done: i, all: 100);
        Clock.Advance(TimeSpan.FromMilliseconds(250));

        cut.WaitForAssertion(() => cut.RenderCount.Should().BeGreaterThan(before));
        cut.RenderCount.Should().BeLessThanOrEqualTo(before + 2);
    }
}
