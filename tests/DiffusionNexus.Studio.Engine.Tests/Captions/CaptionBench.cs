using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Moq;

namespace DiffusionNexus.Studio.Engine.Tests.Captions;

/// <summary>The writer with a real dataset folder and an engine that answers what the test says.</summary>
internal sealed class CaptionBench : IDisposable
{
    public static readonly CaptionWish Wish = new("Describe it", "", null, "");

    public TempFolder Folder { get; } = new();
    public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
    public TestLog Log { get; } = new();
    public FakeEngineProcess Process { get; } = new();
    public FakeEngine Engine { get; } = new();
    public FakePictures Pictures { get; } = new();
    public FakeMemory Memory { get; } = new();
    public DatasetEditor Editor { get; } = new(new DatasetReader(), Mock.Of<IRecycleBin>());
    public CaptionWriter Writer { get; }
    public DatasetVersion Version { get; }

    /// <summary>What the engine writes for the picture with that number, from 1 on in the order it gets them; null: it is still at work.</summary>
    public Func<int, ComfyAnswer?> Answer { get; set; } = n => new ComfyAnswer($"Text {n}.", null);

    /// <summary>The jobs that described a picture.</summary>
    public List<(string Id, string Picture, string Instruction, bool WasThere)> Jobs { get; } = [];

    public int Unloads { get; private set; }

    /// <summary>The model does not leave the card's memory yet.</summary>
    public volatile bool HoldsTheModel;

    public CaptionBench()
    {
        Version = new DatasetVersion(1, Folder.Folder(@"Datasets\Progress Bar\V1"), false, "", false, null, 0, 0, 0, 0, null);
        var model = new ModelFiles(Folder.File(@"Models\model.gguf", 1000), Folder.File(@"Models\mmproj.gguf", 100));
        Engine.Current = new EngineState(EngineStage.Ready, EnginePower.Off, new CardVerdict(FakeCards.Rtx5090, null, null), null,
            new EngineInstalled(Folder.Folder("Engine"), 1, "0.42.0", model, "Qwen", true), null, Folder.At("Engine"));
        Directory.CreateDirectory(Input);
        Process.Use(new EngineStart(Folder.At("python.exe"), Folder.At("Engine", "ComfyUI"), Input, 0, 1));
        Process.Comfy.Answer = Answered;
        Writer = new CaptionWriter(Engine, Process, Memory, Editor, Pictures, Input, Clock, Log.For<CaptionWriter>());
    }

    public string Input => Folder.At("input");

    private ComfyAnswer? Answered(string id, JsonObject workflow)
    {
        int number;
        lock (Jobs)
        {
            if (workflow.Any(n => (string?)n.Value!["class_type"] == "SimpleQwenUnload"))
            {
                if (HoldsTheModel) return null;
                Unloads++;
                return new ComfyAnswer("", null);
            }

            if (Jobs.All(j => j.Id != id))
            {
                var picture = (string)workflow["1"]!["inputs"]!["image"]!;
                Jobs.Add((id, picture, (string)workflow["2"]!["inputs"]!["user_prompt"]!, File.Exists(Path.Combine(Input, picture))));
            }

            number = Jobs.FindIndex(j => j.Id == id) + 1;
        }

        return Answer(number);
    }

    public DatasetMedia Picture(string name, string? caption = null)
    {
        var path = Path.Combine(Version.Folder, name);
        File.WriteAllText(path, "a picture");
        if (caption is not null) SetCaption(name, caption);
        return new DatasetMedia(name, path, false, 9, DateTime.UtcNow, null);
    }

    public void SetCaption(string name, string text) => File.WriteAllText(DatasetFiles.CaptionPath(Path.Combine(Version.Folder, name)), text);

    public string? Caption(string name) => File.Exists(DatasetFiles.CaptionPath(Path.Combine(Version.Folder, name)))
        ? File.ReadAllText(DatasetFiles.CaptionPath(Path.Combine(Version.Folder, name))) : null;

    public CaptionOrder Order(params DatasetMedia[] pictures) =>
        new("Progress Bar", Version, [.. pictures.Select(p => new CaptionTarget(p, Caption(p.Name) ?? ""))], Wish);

    public DatasetMedia[] Pictures3() => [Picture("a.png"), Picture("b.png"), Picture("c.png")];

    public async Task<CaptionRun> RunAsync(params DatasetMedia[] pictures) => await RunAsync(Order(pictures));

    public async Task<CaptionRun> RunAsync(CaptionOrder order)
    {
        Writer.Start(order).Should().BeTrue();
        return await EndedAsync();
    }

    public async Task<CaptionRun> EndedAsync()
    {
        await Pass(() => !Writer.IsRunning, "the run's end");
        return Writer.Current!;
    }

    /// <summary>Time goes on until it is so: all waiting of the writer is by this clock.</summary>
    public async Task Pass(Func<bool> until, string what, double seconds = 0.5)
    {
        for (var i = 0; i < 4000 && !until(); i++)
        {
            Clock.Advance(TimeSpan.FromSeconds(seconds));
            await Task.Delay(1);
        }

        until().Should().BeTrue($"the test waited for {what}");
    }

    public void Dispose()
    {
        Writer.Dispose();
        Folder.Dispose();
    }
}

internal sealed class FakePictures : IEnginePictures
{
    public HashSet<string> Unreadable { get; } = [];

    /// <summary>Why no copy can be written.</summary>
    public Exception? Fails { get; set; }

    public List<(string Name, int LongSide)> Copied { get; } = [];

    public Task<bool> CopyAsync(DatasetMedia media, string target, int longSide, CancellationToken ct)
    {
        if (Fails is { } why) return Task.FromException<bool>(why);
        if (Unreadable.Contains(media.Name)) return Task.FromResult(false);
        lock (Copied) Copied.Add((media.Name, longSide));
        File.Copy(media.Path, target);
        return Task.FromResult(true);
    }
}

internal sealed class FakeMemory : IGraphicsMemory
{
    public CardMemory? Answer { get; set; }

    /// <summary>What it answers before <see cref="Answer"/>, one after the other.</summary>
    public Queue<CardMemory?> Next { get; } = [];

    /// <summary>What happens while the driver is asked.</summary>
    public Action? OnLook { get; set; }

    public Task<CardMemory?> LookAsync(GraphicsCard card, CancellationToken ct)
    {
        OnLook?.Invoke();
        return Task.FromResult(Next.TryDequeue(out var next) ? next : Answer);
    }
}
