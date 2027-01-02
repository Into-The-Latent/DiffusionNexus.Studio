using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Electron.Services.Engine;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>How an installation stands, in the words of the cards, the console and the training window (#170).</summary>
internal static class ProgramWords
{
    /// <summary>One that writes nothing new for so long may hang: then it is said.</summary>
    private const int Quiet = 60;

    public static string Of(InstallationRow row) => row.State switch
    {
        ProgramState.Off => row.HasFailed ? "Failed" : row.IsNew ? "Ready" : "Not running",
        ProgramState.NotInstalled => "Not finished",
        ProgramState.Elsewhere => "Running",
        ProgramState.Updating => "Updating",
        _ => row.State.ToString()
    };

    /// <summary>The badge's colour.</summary>
    public static string? Look(InstallationRow row) => row.State switch
    {
        ProgramState.Running or ProgramState.Elsewhere => "ok",
        ProgramState.Starting or ProgramState.Updating or ProgramState.Stopping or ProgramState.Waiting or ProgramState.Installing or ProgramState.Removing => "warn",
        ProgramState.NotInstalled => "bad",
        _ => row.HasFailed ? "bad" : row.IsNew ? "ok" : null
    };

    public static string For(int seconds) => EngineWords.Since(TimeSpan.FromSeconds(seconds));

    /// <summary>"12 s. " while it starts; empty when nobody knows since when.</summary>
    public static string Time(StartProgress start) => start.Seconds is > 0 and var seconds ? $"{For(seconds)}. " : "";

    /// <summary>How long an update takes already, and what it is at.</summary>
    public static string? Progress(UpdateProgress? update) =>
        update is null ? null : update.Step is { } step ? $"{For(update.Seconds ?? 0)}. {step}…" : update.Seconds is null ? "An update that was begun before Studio was closed is still at work." : null;

    /// <summary>"Installing PyTorch · step 4 of 8 · 3 min 12 s".</summary>
    public static string? Progress(InstallProgress? install) => install switch
    {
        null => null,
        { WaitsFor: { } other } => $"It begins when {other} is installed.",
        { Step: { } step } => $"{step} · step {install.Number} of {install.Of} · {For(install.Seconds ?? 0)}",
        _ => "It begins…"
    };

    /// <summary>What changes every second and is not read out therefore.</summary>
    public static bool IsChanging(InstallationRow row) => row is { State: ProgramState.Starting or ProgramState.Updating or ProgramState.Installing, Said: null };

    /// <summary>What comes of a start: its last line, or in SFW mode, where that may name anything, only that it writes. Null: nothing yet.</summary>
    public static string? Progress(StartProgress start, bool isSfw)
    {
        var quiet = start.QuietSeconds >= Quiet ? $"Nothing new for {For(start.QuietSeconds)}. " : "";
        var said = start.Bytes == 0 ? null : isSfw ? $"It is writing: {SizeText.Of(start.Bytes)} so far." : start.LastLine;
        return quiet.Length == 0 && said is null ? null : (quiet + said).TrimEnd();
    }
}
