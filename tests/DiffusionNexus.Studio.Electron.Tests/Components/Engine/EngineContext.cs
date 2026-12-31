using Bunit;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Engine;

/// <summary>What shows the engine (#117), over an engine and a caption writer that are what the test says, and a clock the test moves.</summary>
public abstract class EngineContext : BunitContext
{
    internal FakeEngine TheEngine { get; } = new() { Current = EngineStates.None };

    internal FakeCaptionWriter Writer { get; } = new();

    /// <summary>What is known of the trainings (#151): none, unless a test says so.</summary>
    internal FakeTrainingWatch Watch { get; } = new();

    internal FakeDesktopShell Shell { get; } = new();

    internal ConsolePanelState Console { get; } = new();

    internal ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));

    protected EngineContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IEngine>(TheEngine);
        Services.AddSingleton<ICaptionWriter>(Writer);
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Training.ITrainingWatch>(Watch);
        Services.AddSingleton<IDesktopShell>(Shell);
        Services.AddSingleton(Console);
        Services.AddSingleton<TimeProvider>(Clock);
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    /// <summary>The engine becomes another one, and the page has drawn it: it does so four times a second at most.</summary>
    internal void Becomes(EngineState state)
    {
        TheEngine.Current = state;
        Clock.Advance(TimeSpan.FromSeconds(1));
    }

    internal static void Click<T>(IRenderedComponent<T> cut, string text) where T : IComponent =>
        cut.InvokeAsync(() => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click()).GetAwaiter().GetResult();

    internal static IReadOnlyList<string> Buttons<T>(IRenderedComponent<T> cut) where T : IComponent =>
        [.. cut.FindAll("button").Select(b => b.TextContent.Trim())];
}
