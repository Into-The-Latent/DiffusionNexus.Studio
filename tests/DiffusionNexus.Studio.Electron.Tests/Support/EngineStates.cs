using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Running;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>The engine in each state a page can meet, made up.</summary>
internal static class EngineStates
{
    public const string Folder = @"X:\Fixture\DiffusionNexusEngine";
    public const long GB = 1L << 30;

    public static CardVerdict Card(int gigabytes = 16) =>
        CardVerdict.Of(new CardAnswer([new GraphicsCard(0, "NVIDIA GeForce RTX 4080", gigabytes * GB, "581.10", new Version(8, 9))], [], DriverMissing: false));

    public static EngineState NotLooked { get; } = new(EngineStage.NotLooked, EnginePower.Off, null, null, null, null, null);

    public static EngineState None { get; } = new(EngineStage.None, EnginePower.Off, Card(), null, null, null, null);

    public static EngineState CannotRun { get; } = None with { Card = Card(gigabytes: 6) };

    public static EngineState Gone { get; } =
        new(EngineStage.FolderGone, EnginePower.Off, Card(), null, null, "The engine's folder cannot be found.", Folder);

    /// <summary>Installed, and the card's driver does not answer.</summary>
    public static EngineState NoCard
    {
        get
        {
            var card = CardVerdict.Of(new CardAnswer([], [], DriverMissing: true));
            return Ready(problem: card.Problem) with { Card = card };
        }
    }

    /// <param name="took">What the steps before this one took; the rest was done before Studio was started.</param>
    public static EngineState Installing(int step, DateTimeOffset since = default, long done = 0, long all = 0, bool isStopping = false, params int[] took) =>
        new(EngineStage.Installing, EnginePower.Off, Card(), new InstallState(step, Took(took), since, done, all, isStopping), null, null, Folder);

    public static EngineState Stopped(int step, string problem, params int[] took) =>
        new(EngineStage.Stopped, EnginePower.Off, Card(), new InstallState(step, Took(took), default, 0, 0, IsStopping: false), null, problem, Folder);

    public static EngineState Ready(EnginePower power = EnginePower.Off, bool modelIsThere = true, string? problem = null, string? comfyVersion = "0.42.0") =>
        new(EngineStage.Ready, power, Card(), null,
            new EngineInstalled(Folder, 14 * GB, comfyVersion, new ModelFiles(@"X:\Fixture\Models\model.gguf", @"X:\Fixture\Models\projector.gguf"),
                "Qwen3-VL-8B-Caption.Q6_K", modelIsThere), problem, Folder);

    /// <summary>A run over <paramref name="count"/> pictures that has finished <paramref name="done"/> of them.</summary>
    public static CaptionRun Run(int done, int count, CaptionRunEnd end = CaptionRunEnd.None, bool isStopping = false, TimeSpan took = default, TimeSpan? left = null)
    {
        var targets = Enumerable.Range(0, count).Select(i => new CaptionTarget(
            new DatasetMedia($"{i}.png", $@"X:\Fixture\Set\V1\{i}.png", IsVideo: false, 1, default, null), "")).ToList();
        var version = new DatasetVersion(1, @"X:\Fixture\Set\V1", false, "", true, null, count, 0, 0, 0, null);
        return new CaptionRun(1, new CaptionOrder("Secret Set", version, targets, new CaptionWish("Describe it.", "", null, "")),
            [.. targets.Select((t, i) => new CaptionEntry(t, i < done ? CaptionStep.Written : i == done && end == CaptionRunEnd.None ? CaptionStep.Writing : CaptionStep.Waiting,
                i < done ? "a text" : null, null, IsTakenBack: false))],
            end, isStopping, took, left, null);
    }

    /// <summary>A run of <paramref name="order"/>: what became of its pictures so far, in order; the rest waits.</summary>
    /// <param name="entries">With the text for a written one, and the reason for one that was skipped or failed.</param>
    public static CaptionRun Run(CaptionOrder order, CaptionRunEnd end, params (CaptionStep Step, string? Say)[] entries) =>
        new(1, order, [.. order.Targets.Select((t, i) => i >= entries.Length ? new CaptionEntry(t, CaptionStep.Waiting, null, null, false)
            : entries[i].Step == CaptionStep.Written ? new CaptionEntry(t, CaptionStep.Written, entries[i].Say, null, false)
            : new CaptionEntry(t, entries[i].Step, null, entries[i].Say, false))], end, false, TimeSpan.FromSeconds(56), null, null);

    private static TimeSpan?[] Took(int[] seconds) =>
        [.. Enumerable.Range(0, InstallState.Steps).Select(i => i < seconds.Length ? TimeSpan.FromSeconds(seconds[i]) : (TimeSpan?)null)];
}
