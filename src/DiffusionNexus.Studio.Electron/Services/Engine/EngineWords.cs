using System.Globalization;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Running;

namespace DiffusionNexus.Studio.Electron.Services.Engine;

/// <summary>
/// What the pages say about the engine (#117): the same words on its page, in the footer and in the Captions step. Never what is being captioned: the
/// footer is on every page, and a dataset may be NSFW.
/// </summary>
internal static class EngineWords
{
    /// <summary>The seven steps of an installation, and what each is about.</summary>
    public static IReadOnlyList<(string Name, string About)> Steps { get; } =
    [
        ("This PC is checked", "Graphics card, driver and free space"),
        ("ComfyUI", "From its own page on GitHub"),
        ("Python", "An environment for the engine alone; yours is not touched"),
        ("PyTorch for your graphics card", "The largest download besides the caption model"),
        ("The parts that write captions", "An add-on for ComfyUI, and a first start to see that it works"),
        ("Caption model", "In the Downloads list, where it can be paused"),
        ("A test caption", "So you know that it works"),
    ];

    /// <summary>Studio has looked, and the card of this PC is not enough.</summary>
    public static bool CannotRun(EngineState state) => state is { Stage: EngineStage.None, Card.Fits: false };

    /// <summary>The page's first line.</summary>
    /// <param name="run">The run that goes on, or the last one.</param>
    /// <returns>The lamp's class ("on", "off", "wait", "bad") and the words.</returns>
    public static (string Lamp, string Text) Head(EngineState state, CaptionRun? run) => state.Stage switch
    {
        _ when state.IsRemoving => ("wait", "Is being removed…"),
        EngineStage.NotLooked => ("off", ""),
        EngineStage.None => ("off", CannotRun(state) ? "Not possible on this PC" : "Not installed"),
        EngineStage.Installing => ("wait", "Is being installed"),
        EngineStage.Stopped => ("bad", "The installation stopped"),
        EngineStage.FolderGone => ("bad", "Its folder is not there"),
        _ when state.IsChangingModel => ("wait", "Trying another model"),
        _ => state.Power switch
        {
            EnginePower.Starting => ("wait", "Starts…"),
            EnginePower.Stopping => ("wait", "Stops…"),
            EnginePower.On => ("on", At(run) is { } at ? $"Writing captions: {at.Number} of {at.Of}" : "On"),
            _ => ("off", "Off"),
        },
    };

    /// <summary>The footer's cell, on every page.</summary>
    public static (string Lamp, string Text) Cell(EngineState state, CaptionRun? run) => state switch
    {
        { IsRemoving: true } => ("wait", "Engine: is being removed…"),
        { Stage: EngineStage.NotLooked } => ("off", "Engine"),
        { Stage: EngineStage.None } => ("off", CannotRun(state) ? "Engine: not possible on this PC" : "Engine: not installed"),
        { Stage: EngineStage.Installing, Install.IsStopping: true } => ("wait", "Engine: the installation stops…"),
        { Stage: EngineStage.Installing } => ("wait", $"Engine: installing, {state.Install?.Step ?? 1} of {InstallState.Steps}"),
        { Stage: EngineStage.Stopped } => ("bad", "Engine: the installation stopped"),
        { Stage: EngineStage.FolderGone } => ("bad", "Engine: its folder is not there"),
        { IsChangingModel: true } => ("wait", "Engine: trying another model"),
        { Power: EnginePower.Starting } => ("wait", "Engine: starts…"),
        { Power: EnginePower.Stopping } => ("wait", "Engine: stops…"),
        { Power: EnginePower.On } => ("on", At(run) is { } at ? $"Engine: writing captions, {at.Number} of {at.Of}" : "Engine: on"),
        { Card.Card: null } => ("bad", "Engine: the graphics card does not answer"),
        { Problem: not null } => ("bad", "Engine: it did not start"),
        { Installed.ModelIsThere: false } => ("bad", "Engine: its model is not there"),
        _ => ("off", "Engine: off"),
    };

    /// <summary>Which picture a run is at; null: none goes on.</summary>
    public static (int Number, int Of)? At(CaptionRun? run) =>
        run is { End: CaptionRunEnd.None }
            ? (Math.Min(run.Entries.Count(e => e.Step is not (CaptionStep.Waiting or CaptionStep.Writing)) + 1, run.Entries.Count), run.Entries.Count)
            : null;

    /// <summary>"Qwen3.5 · your own files".</summary>
    public static string Kind(EngineInstalled engine) => $"{ModelKind.NameOf(engine.Model.Handler)} · {(engine.IsOwnModel ? "your own files" : "from Studio")}";

    /// <summary>"NVIDIA GeForce RTX 4080, 16 GB".</summary>
    public static string Card(GraphicsCard? card) => card is null ? "–" : $"{card.Name}, {card.Gigabytes} GB";

    /// <summary>How long something has been going on: whole seconds, so it counts evenly.</summary>
    public static string Since(TimeSpan passed) =>
        passed.TotalSeconds < 60 ? $"{((int)Math.Max(0, passed.TotalSeconds)).ToString(CultureInfo.InvariantCulture)} s" : DurationText.Of(passed);

    /// <summary>How much of the whole installation is done, in steps: only the model's download can be measured.</summary>
    public static double StepsDone(InstallState install) =>
        install.Step - 1 + (install.BytesOfAll > 0 ? Math.Clamp((double)install.BytesDone / install.BytesOfAll, 0, 1) : 0);

    /// <summary>"3.0 GB of 6.0 GB".</summary>
    public static string Loaded(InstallState install) => $"{SizeText.Of(install.BytesDone)} of {SizeText.Of(install.BytesOfAll)}";

    /// <summary>A bar's style, "width:42.5%".</summary>
    public static string Width(double done, double all) =>
        $"width:{(all > 0 ? Math.Clamp(done / all * 100, 0, 100) : 0).ToString("0.#", CultureInfo.InvariantCulture)}%";

    /// <summary>What Windows gets besides the engine; null: nothing.</summary>
    public static string? AlsoInstalled(bool git, bool runtime) => (git, runtime) switch
    {
        (true, true) => "Git and Microsoft's Visual C++ runtime are missing on this PC and get installed. Windows may ask for your permission for each of the two.",
        (true, false) => "Git is missing on this PC and gets installed. Windows may ask for your permission.",
        (false, true) => "Microsoft's Visual C++ runtime is missing on this PC and gets installed. Windows may ask for your permission.",
        _ => null,
    };
}
