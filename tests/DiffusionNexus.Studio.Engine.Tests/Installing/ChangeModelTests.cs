using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

/// <summary>Another model for the engine (#144). Whatever goes wrong, at whatever moment: the engine goes on with the one it had.</summary>
public sealed class ChangeModelTests : IDisposable
{
    private const string Kept = " Nothing was changed; the Console says why.";

    private readonly EngineBench _bench = new();

    public void Dispose() => _bench.Dispose();

    /// <summary>The user's own, in a folder of his.</summary>
    private ModelFiles Own(string architecture = "qwen35", string folder = "Mine")
    {
        var files = new ModelFiles(_bench.Folder.File($@"{folder}\Newer.Q8.gguf"), _bench.Folder.File($@"{folder}\Newer.mmproj.gguf")) { Handler = ModelKind.Of(architecture) };
        File.WriteAllBytes(files.Model, Gguf.Model(architecture));
        File.WriteAllBytes(files.Projector, Gguf.Projector());
        return files;
    }

    private async Task<ModelChange> ChangedAsync(ModelFiles? to)
    {
        _bench.Host.ChangeModel(to);
        return await OverAsync();
    }

    private async Task<ModelChange> OverAsync()
    {
        await Wait.Until(() => _bench.Host.Current.ModelChange is { IsOver: true }, "the change's end");
        return _bench.Host.Current.ModelChange!;
    }

    /// <summary>The last job that described a picture was for this model.</summary>
    private string LastConfig() => (string)_bench.Process.Comfy.Queued.Last(q => q.Workflow["2"]!["inputs"]!["config_override"] is not null).Workflow["2"]!["inputs"]!["config_override"]!;

    // ---------- it works ----------

    [Fact]
    public async Task The_users_model_writes_from_now_on_also_after_a_restart()
    {
        await _bench.InstalledAsync();
        var own = Own();

        var change = await ChangedAsync(own);

        (change.Name, change.Problem, change.Caption).Should().Be(("Newer.Q8", null, "A red house under a yellow sun."));
        LastConfig().Should().Contain("Newer.Q8.gguf").And.Contain("\"qwen35\"");
        _bench.Process.Comfy.Queued[^1].Workflow["2"]!["class_type"]!.GetValue<string>().Should().Be("SimpleQwenUnload", "the card gets its memory back");
        _bench.Process.HasWork.Should().BeFalse();
        IsTheUsers(_bench.Host.Current);

        var host = _bench.Restart();
        await host.StartAsync();
        IsTheUsers(host.Current);
        _bench.Log.NoMessageHolds("Newer", _bench.Folder.Path);

        void IsTheUsers(EngineState state) => (state.Stage, state.Installed!.Model, state.Installed.ModelName, state.Installed.IsOwnModel, state.Installed.ModelIsThere)
            .Should().Be((EngineStage.Ready, own, "Newer.Q8", true, true));
    }

    [Fact]
    public async Task The_way_back_fetches_Studios_model_when_it_is_not_there()
    {
        await _bench.InstalledAsync();
        var before = _bench.Host.Current.Installed!.Model;
        await ChangedAsync(Own());
        File.Delete(before.Model);
        _bench.Model.There = null;
        var seen = new List<ModelChange>();
        _bench.Host.Changed += () => { if (_bench.Host.Current.ModelChange is { } change) lock (seen) seen.Add(change); };
        _bench.Model.While = (progress, _) =>
        {
            progress(3, 9);
            return Task.CompletedTask;
        };

        (await ChangedAsync(null)).Problem.Should().BeNull();

        lock (seen) seen.Should().Contain(new ModelChange("Qwen3-VL-8B.Q8_0", true, 3, 9)).And.Contain(c => !c.IsFetching && !c.IsOver);
        (_bench.Host.Current.Installed!.Model, _bench.Host.Current.Installed.IsOwnModel).Should().Be((before, false));
        LastConfig().Should().Contain("\"qwen3\"");
    }

    [Fact]
    public async Task What_Studios_model_would_mean_is_said_before()
    {
        await _bench.InstalledAsync();
        (await _bench.Host.ModelOfferAsync()).Should().Be(new ModelOffer("Qwen3-VL-8B.Q8_0", 0, Path.Combine(_bench.Comfy, "models", "LLM"), null) { IsInUse = true });

        await ChangedAsync(Own());
        (await _bench.Host.ModelOfferAsync()).IsInUse.Should().BeFalse();

        Directory.Delete(Path.Combine(_bench.Comfy, "models", "LLM"), true);
        _bench.Model.There = null;
        (await _bench.Host.ModelOfferAsync()).Should().Be(new ModelOffer("Qwen3-VL-8B.Q8_0", FakeModel.Size, null, null));

        _bench.Cards.Answer = new([], [], true);
        (await _bench.Host.ModelOfferAsync()).Problem.Should().Contain("does not answer");
        _bench.Cards.Answer = new([FakeCards.Rtx5090], [], false);
        _bench.Sdk.Entry = null;
        (await _bench.Host.ModelOfferAsync()).Problem.Should().Be(EngineCheck.NoEntry);
    }

    [Fact]
    public async Task Files_that_are_looked_at_say_when_they_are_too_large_for_the_card()
    {
        await _bench.InstalledAsync();
        var own = Own();
        (await _bench.Host.LookAtModelAsync(own.Model, own.Projector)).Should().Be(new OwnModel(own, new FileInfo(own.Model).Length + new FileInfo(own.Projector).Length, null));

        Sparse.Make(own.Model, 31L << 30, 0);
        using (var stream = File.OpenWrite(own.Model)) stream.Write(Gguf.Model("qwen35"));

        var look = await _bench.Host.LookAtModelAsync(own.Model, own.Projector);
        (look.Files, look.IsLargerThanTheCard).Should().Be((own, true));
    }

    // ---------- it does not ----------

    public enum Fault
    {
        NodeError,
        NoWords,
        Broken,
        Refused,
        DoesNotStart,
        FileGone
    }

    [Theory]
    [InlineData(Fault.NodeError), InlineData(Fault.NoWords), InlineData(Fault.Broken), InlineData(Fault.Refused), InlineData(Fault.DoesNotStart), InlineData(Fault.FileGone)]
    public async Task A_model_that_does_not_work_changes_nothing(Fault fault)
    {
        await _bench.InstalledAsync();
        var (note, installed, own) = (_bench.Note, _bench.Host.Current.Installed, Own());
        _bench.Process.Comfy.Answer = (_, _) => fault switch
        {
            Fault.NodeError => new ComfyAnswer("❌ Inference failed: Failed to load model from file", null),
            Fault.NoWords => new ComfyAnswer("…", null),
            Fault.Broken => throw new HttpRequestException("The engine is gone."),
            Fault.Refused => throw new ComfyException("no"),
            _ => new ComfyAnswer("A house.", null)
        };
        if (fault == Fault.DoesNotStart)
        {
            _bench.Process.Die();
            _bench.Process.Fails = "The engine did not start.";
        }

        if (fault == Fault.FileGone) File.Delete(own.Projector);

        var change = await ChangedAsync(own);

        change.Problem.Should().Be(fault switch
        {
            Fault.DoesNotStart => "The engine did not start.",
            Fault.FileGone => "Newer.mmproj.gguf is not there.",
            _ => "The engine could not write a test caption with this model." + Kept
        });
        _bench.Note.Should().BeEquivalentTo(note);
        (_bench.Host.Current.Stage, _bench.Host.Current.Installed).Should().Be((EngineStage.Ready, installed));
        _bench.Process.HasWork.Should().BeFalse();

        // Half a model must not stay in the card's memory. One whose files are not there never got into it.
        _bench.Process.Power.Should().Be(fault == Fault.FileGone ? EnginePower.On : EnginePower.Off);

        _bench.Process.Fails = null;
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("A house.", null);
        (await ChangedAsync(Own())).Problem.Should().BeNull("another try is possible");
    }

    // What llama.cpp says of a model, and of the part that sees, that came out after it.
    [Theory]
    [InlineData("llama_model_load: error loading model: error loading model architecture: unknown model architecture: 'qwen5'")]
    [InlineData("clip_init: failed to load model: load_hparams: unknown projector type: qwen5vl_merger")]
    public async Task A_model_that_is_newer_than_the_engine_is_called_that(string line)
    {
        await _bench.InstalledAsync();
        _bench.Memory.Answer = new CardMemory(1L << 30, []);
        _bench.Process.LastLines = $"something\n{line}\nsomething else";
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("❌ Inference failed: Failed to load model from file", null);

        (await ChangedAsync(Own())).Problem.Should().Be("The engine is too old for this kind of model. A newer Studio may bring an engine that knows it." + Kept);
    }

    [Fact]
    public async Task On_a_full_card_it_says_what_to_do()
    {
        await _bench.InstalledAsync();
        _bench.Memory.Answer = new CardMemory(1L << 30, [new MemoryUser("UnrealEditor", 26L << 30)]);
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("…", null);

        (await ChangedAsync(Own())).Problem.Should().Be(
            "The test caption did not work, and the graphics card is nearly full: 1.0 GB are free, about 1.5 GB are needed. Close what you do not need and try it again.");
    }

    // Closing programs never helps then.
    [Fact]
    public async Task A_model_larger_than_the_card_that_fails_says_so()
    {
        await _bench.InstalledAsync();
        _bench.Memory.Answer = new CardMemory(30L << 30, []);
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("❌ Inference failed: Failed to load model from file", null);

        (await ChangedAsync(TooLarge())).Problem.Should().Be(
            "The test caption did not work. The model needs about 41.5 GB of the graphics card's memory, and the card has 32.0 GB. The Console says why.");
    }

    [Fact]
    public async Task A_model_larger_than_the_card_is_asked_about_as_that()
    {
        await _bench.InstalledAsync();
        (await ChangedAsync(TooLarge())).Problem.Should().BeNull();
        var card = _bench.Host.Current.Card!.Card!;
        var files = _bench.Host.Current.Installed!.Model;

        _bench.Memory.Answer = new CardMemory(25L << 30, []) { EngineBytes = 5L << 30 };
        var full = await _bench.Memory.TooFullAsync(card, files, _bench.Log.For<ChangeModelTests>(), default);
        full!.TooSmallCardBytes.Should().Be(card.MemoryBytes);
        full.NeededBytes.Should().BeGreaterThan(41L << 30, "what the engine holds already is a part of it");

        File.WriteAllBytes(files.Model, Gguf.Model());
        _bench.Memory.Answer = new CardMemory(1L << 30, []);
        (await _bench.Memory.TooFullAsync(card, files, _bench.Log.For<ChangeModelTests>(), default))!.TooSmallCardBytes.Should().BeNull();
    }

    private ModelFiles TooLarge()
    {
        var own = Own();
        Sparse.Make(own.Model, 40L << 30, 0);
        using var stream = File.OpenWrite(own.Model);
        stream.Write(Gguf.Model("qwen35"));
        return own;
    }

    [Fact]
    public async Task A_note_that_cannot_be_written_keeps_the_old_model()
    {
        await _bench.InstalledAsync();
        var note = _bench.Note;
        using (new FileStream(Path.Combine(_bench.Engine, EngineNote.FileName), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (await ChangedAsync(Own())).Problem.Should().Be("The model works, but Studio could not write into the engine's folder." + Kept);
        }

        _bench.Note.Should().BeEquivalentTo(note);
        _bench.Host.Current.Installed!.IsOwnModel.Should().BeFalse();
    }

    // The caption came, so the card was not too full.
    [Fact]
    public async Task On_a_full_card_that_was_enough_the_note_is_what_did_not_work()
    {
        await _bench.InstalledAsync();
        _bench.Memory.Answer = new CardMemory(1L << 30, [new MemoryUser("UnrealEditor", 26L << 30)]);
        using (new FileStream(Path.Combine(_bench.Engine, EngineNote.FileName), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (await ChangedAsync(Own())).Problem.Should().Be("The model works, but Studio could not write into the engine's folder." + Kept);
        }
    }

    // Its thoughts may be cut off at the longest answer, and nothing in the text says so then.
    [Fact]
    public async Task That_a_model_thinks_all_the_same_is_remembered()
    {
        await _bench.InstalledAsync();
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("Let me look.</think>\n\nA house.", null);

        (await ChangedAsync(Own())).Caption.Should().Be("A house.");

        _bench.Host.Current.Installed!.Model.Thinks.Should().BeTrue();
        _bench.Note.ModelFiles!.Thinks.Should().BeTrue();
    }

    // ---------- it is stopped ----------

    [Fact]
    public async Task Stopped_while_it_is_tried_the_old_model_stays()
    {
        await _bench.InstalledAsync();
        var note = _bench.Note;
        await TryingAsync();

        _bench.Host.StopChangingModel();

        _bench.Host.Current.ModelChange!.Should().Match<ModelChange>(c => c.IsStopping || c.IsOver);
        (await OverAsync()).Problem.Should().Be("Stopped. The engine keeps the model it had.");
        _bench.Note.Should().BeEquivalentTo(note);
        _bench.Host.Current.Stage.Should().Be(EngineStage.Ready);
        _bench.Process.Stops.Should().Equal(StopReason.ByUser);
    }

    [Fact]
    public async Task An_engine_that_is_turned_off_meanwhile_is_a_stop_too()
    {
        await _bench.InstalledAsync();
        await TryingAsync();
        _bench.Process.Comfy.Answer = (_, _) => throw new HttpRequestException("The engine is gone.");

        await _bench.Host.TurnOffAsync();
        _bench.Clock.Advance(TimeSpan.FromSeconds(1));

        (await OverAsync()).Problem.Should().Be("Stopped. The engine keeps the model it had.");
    }

    [Fact]
    public async Task Stopped_while_it_is_fetched_the_engine_goes_on()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        Directory.Delete(Path.Combine(_bench.Comfy, "models", "LLM"), true);
        _bench.Model.There = null;
        var fetching = new TaskCompletionSource();
        _bench.Model.While = (_, ct) =>
        {
            fetching.SetResult();
            return Task.Delay(Timeout.Infinite, ct);
        };
        _bench.Host.ChangeModel(null);
        await fetching.Task;

        _bench.Host.StopChangingModel();

        await OverAsync();
        _bench.Host.Current.Installed!.IsOwnModel.Should().BeTrue();
        _bench.Process.Power.Should().Be(EnginePower.On, "it had nothing to do with that");
    }

    [Fact]
    public async Task Studio_that_is_closed_meanwhile_finds_the_old_model()
    {
        await _bench.InstalledAsync();
        var installed = _bench.Host.Current.Installed;
        await TryingAsync();

        await _bench.Host.EndAsync();

        _bench.Process.Power.Should().Be(EnginePower.Off);
        var host = _bench.Restart();
        await host.StartAsync();
        (host.Current.Stage, host.Current.Installed, host.Current.ModelChange).Should().Be((EngineStage.Ready, installed, null));
    }

    // ---------- at the same time ----------

    [Fact]
    public async Task While_it_goes_nothing_else_touches_the_engine()
    {
        await _bench.InstalledAsync();
        var own = Own();
        await TryingAsync();
        var jobs = _bench.Process.Comfy.Queued.Count;

        _bench.Host.ChangeModel(null);
        _bench.Host.FetchModel();
        await _bench.Host.LookAgainAsync();
        (await _bench.Host.RemoveAsync()).Should().Be("Another model is being tried out for the engine. Wait for it, or stop that first.");
        (await _bench.Host.RemoveUnusedModelAsync()).Should().NotBeNull();

        (_bench.Host.Current.Stage, _bench.Host.Current.IsChangingModel, _bench.Process.Comfy.Queued.Count).Should().Be((EngineStage.Ready, true, jobs));
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("A house.", null);
        _bench.Clock.Advance(TimeSpan.FromSeconds(1));
        (await OverAsync()).Problem.Should().BeNull();
        _bench.Host.Current.Installed!.Model.Should().Be(own);
    }

    [Fact]
    public async Task An_engine_that_is_at_work_is_left_alone()
    {
        await _bench.InstalledAsync();
        using (_bench.Process.Work())
        {
            (await ChangedAsync(Own())).Problem.Should().Be(EngineHost.AtWorkText);
        }

        _bench.Process.Power.Should().Be(EnginePower.On);
        _bench.Host.Current.Installed!.IsOwnModel.Should().BeFalse();
    }

    [Fact]
    public async Task How_it_ended_stays_until_it_was_read()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        await _bench.Host.LookAgainAsync();
        _bench.Host.Current.ModelChange.Should().NotBeNull();

        _bench.Host.DismissModelChange();

        _bench.Host.Current.ModelChange.Should().BeNull();
    }

    // Studio has nothing to fetch in its place, and another model must not come in without a word.
    [Fact]
    public async Task The_users_model_that_is_gone_is_not_fetched()
    {
        await _bench.InstalledAsync();
        var own = Own();
        await ChangedAsync(own);
        File.Delete(own.Model);

        await _bench.Host.LookAgainAsync();
        _bench.Host.FetchModel();

        (_bench.Host.Current.Stage, _bench.Host.Current.Installed!.ModelIsThere).Should().Be((EngineStage.Ready, false));
    }

    private async Task TryingAsync()
    {
        _bench.Process.Comfy.Answer = (_, _) => null;
        var before = _bench.Process.Comfy.Queued.Count;
        _bench.Host.ChangeModel(Own());
        await Wait.Until(() => _bench.Process.Comfy.Queued.Count > before, "the test caption");
    }

    // ---------- what is not needed any more ----------

    private void HasSizes() =>
        _bench.Sdk.Entry = _bench.Sdk.Entry! with { Sizes = [new(8, new Uri("https://huggingface.co/a/b/resolve/main/model.gguf"), new Uri("https://huggingface.co/a/b/resolve/main/mmproj.gguf"))] };

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task Studios_model_can_be_deleted_when_it_is_not_used_any_more(bool isInTheCatalog)
    {
        // A later catalog has another one.
        if (isInTheCatalog) HasSizes();
        _bench.Model.Content = (new byte[100], "projector"u8.ToArray());
        await _bench.InstalledAsync();
        var studios = _bench.Host.Current.Installed!.Model;
        (await _bench.Host.LookForUnusedModelAsync()).Should().BeNull("the engine writes with it");
        await ChangedAsync(Own());
        var mine = _bench.Folder.File(@"DiffusionNexusEngine\ComfyUI\models\LLM\another.gguf");

        (await _bench.Host.LookForUnusedModelAsync()).Should().Be(new UnusedModel("model", 100 + "projector".Length));
        (await _bench.Host.RemoveUnusedModelAsync()).Should().BeNull();

        (File.Exists(studios.Model), File.Exists(studios.Projector), File.Exists(mine), File.Exists(_bench.Host.Current.Installed!.Model.Model)).Should().Be((false, false, true, true));
        (await _bench.Host.LookForUnusedModelAsync()).Should().BeNull();
        _bench.Model.Downloads.Should().Equal(("forgotten", _bench.Engine, true));
    }

    // The user chose the very files Studio had fetched, by the path of a link.
    [Fact]
    public async Task A_model_in_use_is_not_deleted_whatever_path_leads_to_it()
    {
        HasSizes();
        await _bench.InstalledAsync();
        var models = Path.Combine(_bench.Comfy, "models", "LLM");
        File.WriteAllBytes(Path.Combine(models, "model.gguf"), Gguf.Model());
        File.WriteAllBytes(Path.Combine(models, "mmproj.gguf"), Gguf.Projector());
        await Links.MakeAsync(_bench.Folder.At("Link"), models);
        (await ChangedAsync(new ModelFiles(_bench.Folder.At("Link", "model.gguf"), _bench.Folder.At("Link", "mmproj.gguf")))).Problem.Should().BeNull();

        (await _bench.Host.LookForUnusedModelAsync()).Should().BeNull();
        await _bench.Host.RemoveUnusedModelAsync();

        Directory.GetFiles(models).Should().HaveCount(2);
        Directory.Delete(_bench.Folder.At("Link"));
    }

    // Whether they are the files that lie there cannot be told then.
    [Fact]
    public async Task While_the_model_in_use_cannot_be_reached_nothing_is_deleted()
    {
        HasSizes();
        await _bench.InstalledAsync();
        var models = Path.Combine(_bench.Comfy, "models", "LLM");
        File.WriteAllBytes(Path.Combine(models, "model.gguf"), Gguf.Model());
        File.WriteAllBytes(Path.Combine(models, "mmproj.gguf"), Gguf.Projector());
        await Links.MakeAsync(_bench.Folder.At("Link"), models);
        (await ChangedAsync(new ModelFiles(_bench.Folder.At("Link", "model.gguf"), _bench.Folder.At("Link", "mmproj.gguf")))).Problem.Should().BeNull();
        Directory.Delete(_bench.Folder.At("Link"));

        (await _bench.Host.LookForUnusedModelAsync()).Should().BeNull();
        await _bench.Host.RemoveUnusedModelAsync();

        Directory.GetFiles(models).Should().HaveCount(2);
    }

    // The same file in another size, from where Studio would fetch it on another PC: the name alone says nothing about who put it there.
    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task The_users_files_stay_the_users_also_under_a_name_of_the_catalog(bool isChosenByALink)
    {
        _bench.Sdk.Entry = _bench.Sdk.Entry! with { Sizes = [Size(8, "model", "mmproj"), Size(24, "model.Q8", "mmproj.Q8")] };
        await _bench.InstalledAsync();
        var studios = _bench.Host.Current.Installed!.Model;
        var models = Path.Combine(_bench.Comfy, "models", "LLM");
        var his = new[] { "model.Q8.gguf", "mmproj.Q8.gguf" };
        File.WriteAllBytes(Path.Combine(models, his[0]), Gguf.Model());
        File.WriteAllBytes(Path.Combine(models, his[1]), Gguf.Projector());
        if (isChosenByALink) await Links.MakeAsync(_bench.Folder.At("Link"), models);
        var from = isChosenByALink ? _bench.Folder.At("Link") : models;

        (await ChangedAsync(new ModelFiles(Path.Combine(from, his[0]), Path.Combine(from, his[1])))).Problem.Should().BeNull();
        (await _bench.Host.LookAtContentsAsync()).OtherFiles.Should().Be(2);

        (await ChangedAsync(Own())).Problem.Should().BeNull();
        (await _bench.Host.LookAtContentsAsync()).OtherFiles.Should().Be(2);
        (await _bench.Host.LookForUnusedModelAsync())!.Bytes.Should().Be("model".Length + "projector".Length);
        await _bench.Host.RemoveUnusedModelAsync();

        Directory.GetFiles(models).Select(Path.GetFileName).Should().BeEquivalentTo(his);
        File.Exists(studios.Model).Should().BeFalse();
        if (isChosenByALink) Directory.Delete(_bench.Folder.At("Link"));
    }

    // ---------- only what Studio has fetched, as it fetched it (review round 2) ----------

    private string Models => Path.Combine(_bench.Comfy, "models", "LLM");

    /// <summary>The user puts two files where Studio fetches to.</summary>
    private ModelFiles Put(string model, string projector)
    {
        var files = new ModelFiles(Path.Combine(Models, model), Path.Combine(Models, projector)) { Handler = ModelKind.Qwen3 };
        File.WriteAllBytes(files.Model, Gguf.Model());
        File.WriteAllBytes(files.Projector, Gguf.Projector());
        return files;
    }

    private async Task StayAsync(ModelFiles his)
    {
        (await _bench.Host.LookForUnusedModelAsync()).Should().BeNull();
        await _bench.Host.RemoveUnusedModelAsync();
        (File.Exists(his.Model), File.Exists(his.Projector)).Should().Be((true, true));
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task Another_size_of_the_catalog_that_the_user_put_there_is_never_offered(bool isTried)
    {
        _bench.Sdk.Entry = _bench.Sdk.Entry! with { Sizes = [Size(8, "model", "mmproj"), Size(24, "model.Q8", "mmproj.Q8")] };
        await _bench.InstalledAsync();
        var his = Put("model.Q8.gguf", "mmproj.Q8.gguf");
        if (isTried)
        {
            _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("❌ no", null);
            (await ChangedAsync(his)).Problem.Should().NotBeNull();
        }

        await StayAsync(his);
        (await _bench.Host.LookAtContentsAsync()).OtherFiles.Should().Be(2);
    }

    // A backup, or a model of his own that kept the name.
    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task A_name_is_Studios_only_as_long_as_its_file_is_there(bool isDeletedByStudio)
    {
        HasSizes();
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        if (isDeletedByStudio) (await _bench.Host.RemoveUnusedModelAsync()).Should().BeNull();
        else Directory.Delete(Models, true);
        Directory.CreateDirectory(Models);

        var his = Put("model.gguf", "mmproj.gguf");
        (await ChangedAsync(his)).Problem.Should().BeNull();
        (await _bench.Host.LookAtContentsAsync()).OtherFiles.Should().Be(2);

        (await ChangedAsync(Own())).Problem.Should().BeNull();
        await StayAsync(his);
    }

    // The same name and even the same size: a model in the same quantization has it.
    [Fact]
    public async Task A_file_that_was_replaced_is_not_Studios_any_more()
    {
        HasSizes();
        await _bench.InstalledAsync();
        var studios = _bench.Host.Current.Installed!.Model;
        await ChangedAsync(Own());
        foreach (var file in new[] { studios.Model, studios.Projector })
        {
            File.WriteAllText(file, new string('x', (int)new FileInfo(file).Length));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
        }

        await StayAsync(studios);
    }

    [Theory]
    [InlineData(""), InlineData("LLM"), InlineData(@"models\configs"), InlineData(@"user\models"), InlineData(@"models\LLM")]
    public async Task The_users_model_is_counted_as_the_users_wherever_it_lies(string place)
    {
        await _bench.InstalledAsync();
        (await ChangedAsync(Own(folder: Path.Combine(@"DiffusionNexusEngine\ComfyUI", place)))).Problem.Should().BeNull();

        (await _bench.Host.LookAtContentsAsync()).OtherFiles.Should().Be(2);
    }

    // 9 GB that nobody would find again: it was fetched, and then it did not work.
    [Fact]
    public async Task What_a_failed_way_back_has_fetched_can_be_deleted()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        await FetchedAnewAsync(new ComfyAnswer("❌ no", null));

        (await _bench.Host.LookForUnusedModelAsync()).Should().Be(new UnusedModel("model", "model".Length + "projector".Length));
        (await _bench.Host.RemoveUnusedModelAsync()).Should().BeNull();
        Directory.GetFiles(Models).Should().BeEmpty();
    }

    // Studio was closed in the middle, and the list of downloads went on at its next start.
    [Fact]
    public async Task What_arrives_after_Studio_was_closed_is_known_by_its_size()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        Directory.Delete(Models, true);
        _bench.Model.There = null;
        _bench.Model.Bytes = 7;
        var fetching = new TaskCompletionSource();
        _bench.Model.While = (_, ct) =>
        {
            fetching.SetResult();
            return Task.Delay(Timeout.Infinite, ct);
        };
        _bench.Host.ChangeModel(null);
        await fetching.Task;
        await _bench.Host.EndAsync();
        Directory.CreateDirectory(Models);
        File.WriteAllText(Path.Combine(Models, "model.gguf"), "arrived");
        _bench.Model.Arrived.Add(Path.Combine(Models, "model.gguf"));

        var host = _bench.Restart();
        await host.StartAsync();

        (await host.LookForUnusedModelAsync()).Should().Be(new UnusedModel("model", 7));
        File.WriteAllText(Path.Combine(Models, "model.gguf"), "his own one");
        (await host.LookForUnusedModelAsync()).Should().BeNull();
    }

    [Fact]
    public async Task All_old_models_are_named()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        File.Move(Path.Combine(Models, "model.gguf"), Path.Combine(Models, "older.gguf"));
        var note = _bench.Note;
        (note with { Fetched = [FetchedFile.Of(new FileInfo(Path.Combine(Models, "older.gguf")))] }).Write(_bench.Engine);
        await _bench.Restart().StartAsync();
        await FetchedAnewAsync(new ComfyAnswer("❌ no", null));

        (await _bench.Host.LookForUnusedModelAsync())!.Name.Should().Be("model, older");
    }

    private async Task FetchedAnewAsync(ComfyAnswer answer)
    {
        foreach (var file in new[] { "model.gguf", "mmproj.gguf" }) File.Delete(Path.Combine(Models, file));
        _bench.Model.There = null;
        _bench.Process.Comfy.Answer = (_, _) => answer;
        (await ChangedAsync(null)).Problem.Should().NotBeNull();
    }

    private static ModelSize Size(int gigabytes, string model, string projector) =>
        new(gigabytes, new Uri($"https://huggingface.co/a/b/resolve/main/{model}.gguf"), new Uri($"https://huggingface.co/a/b/resolve/main/{projector}.gguf"));

    // Studio's own files that the user picked by hand are still Studio's.
    [Fact]
    public async Task What_Studio_fetched_does_not_become_the_users_by_being_chosen()
    {
        HasSizes();
        _bench.Model.Content = (Gguf.Model(), Gguf.Projector());
        await _bench.InstalledAsync();
        var studios = _bench.Host.Current.Installed!.Model;

        (await ChangedAsync(studios with { Handler = ModelKind.Qwen3 })).Problem.Should().BeNull();
        (await ChangedAsync(Own())).Problem.Should().BeNull();

        (await _bench.Host.LookForUnusedModelAsync()).Should().NotBeNull();
    }

    [Fact]
    public async Task A_file_that_is_held_stays_and_it_is_said()
    {
        HasSizes();
        await _bench.InstalledAsync();
        var studios = _bench.Host.Current.Installed!.Model;
        await ChangedAsync(Own());
        using var held = new FileStream(studios.Model, FileMode.Open, FileAccess.Read, FileShare.Read);

        (await _bench.Host.RemoveUnusedModelAsync()).Should().Be("Another program uses a file of the old model. The Console says which one.");
    }

    [Fact]
    public async Task The_users_model_in_the_engines_folder_counts_as_the_users()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own(folder: @"DiffusionNexusEngine\ComfyUI\models\LLM"));

        var contents = await _bench.Host.LookAtContentsAsync();

        contents.OtherFiles.Should().Be(2);
        contents.Parts.Single(p => p.Part == "Caption model").Bytes.Should().Be("model".Length + "projector".Length, "Studio has fetched it");
    }

    [Fact]
    public async Task An_engine_of_an_older_Studio_has_Studios_model()
    {
        await _bench.InstalledAsync();
        var text = File.ReadAllText(Path.Combine(_bench.Engine, EngineNote.FileName));

        text.Should().NotContain("handler").And.NotContain("isOwnModel").And.NotContain("thinks");
        (_bench.Note.ModelFiles!.Handler, _bench.Note.IsOwnModel).Should().Be((ModelKind.Qwen3, false));
    }

    // It has noted nothing of what it has fetched.
    [Fact]
    public async Task What_an_older_Studio_writes_with_counts_as_fetched()
    {
        await _bench.InstalledAsync();
        (_bench.Note with { Fetched = null }).Write(_bench.Engine);
        _bench.Model.Arrived.Clear();
        await _bench.Restart().StartAsync();
        (await ChangedAsync(Own())).Problem.Should().BeNull();

        (await _bench.Host.LookForUnusedModelAsync()).Should().Be(new UnusedModel("model", "model".Length + "projector".Length));
    }

    // ---------- only what Studio has fetched (review round 3) ----------

    // "Nothing to download": the user had put it there himself.
    [Fact]
    public async Task A_model_Studio_only_found_is_never_offered()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        (await _bench.Host.RemoveUnusedModelAsync()).Should().BeNull();
        _bench.Model.There = null;
        var fetches = _bench.Model.Fetches;
        var his = Put("model.gguf", "mmproj.gguf");

        (await ChangedAsync(null)).Problem.Should().BeNull();
        _bench.Model.Fetches.Should().Be(fetches);
        (await ChangedAsync(Own())).Problem.Should().BeNull();

        await StayAsync(his);
    }

    // The same at the installation of an engine.
    [Fact]
    public async Task A_model_the_installation_only_found_is_never_offered()
    {
        Directory.CreateDirectory(_bench.Folder.At("Models"));
        var his = Own(folder: "Models");
        _bench.Model.There = his;
        await _bench.InstalledAsync();
        _bench.Note.Fetched.Should().BeEmpty("it is known that nothing was fetched");
        (await ChangedAsync(Own())).Problem.Should().BeNull();

        await StayAsync(his);
    }

    // The very file Studio wanted, so its size is right too.
    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task After_a_failed_download_the_file_brought_by_hand_is_the_users(bool isChosen)
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        await _bench.Host.RemoveUnusedModelAsync();
        _bench.Model.There = null;
        _bench.Model.Bytes = Gguf.Model().Length;
        _bench.Model.While = (_, _) => throw new EngineProblemException("The caption model could not be downloaded.");
        (await ChangedAsync(null)).Problem.Should().NotBeNull();

        var his = Put("model.gguf", "mmproj.gguf");
        if (isChosen) (await ChangedAsync(his)).Problem.Should().BeNull();
        (await _bench.Host.LookAtContentsAsync()).OtherFiles.Should().Be(2);
        (await ChangedAsync(Own())).Problem.Should().BeNull();

        await StayAsync(his);
    }

    // One of the two arrived, the other did not.
    [Fact]
    public async Task Half_a_model_that_arrived_can_be_deleted_also_when_a_file_of_it_was_held()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        await _bench.Host.RemoveUnusedModelAsync();
        _bench.Model.There = null;
        _bench.Model.Bytes = 7;
        _bench.Model.While = (_, _) =>
        {
            File.WriteAllText(Path.Combine(Models, "model.gguf"), "arrived");
            File.WriteAllText(Path.Combine(Models, "mmproj.gguf.part"), "1234");
            _bench.Model.Arrived.Add(Path.Combine(Models, "model.gguf"));
            throw new EngineProblemException("The caption model could not be downloaded.");
        };
        (await ChangedAsync(null)).Problem.Should().NotBeNull();

        (await _bench.Host.LookForUnusedModelAsync()).Should().Be(new UnusedModel("model", 11));
        using (new FileStream(Path.Combine(Models, "model.gguf"), FileMode.Open, FileAccess.Read, FileShare.Read))
            (await _bench.Host.RemoveUnusedModelAsync()).Should().NotBeNull();

        (await _bench.Host.LookForUnusedModelAsync()).Should().Be(new UnusedModel("model", 7), "the list of downloads has forgotten it, the note has not");
        (await _bench.Host.RemoveUnusedModelAsync()).Should().BeNull();
        Directory.GetFiles(Models).Should().BeEmpty();
    }

    [Fact]
    public async Task Behind_a_link_nothing_is_offered()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        var elsewhere = _bench.Folder.At("Elsewhere");
        Directory.Move(Models, elsewhere);
        await Links.MakeAsync(Models, elsewhere);

        (await _bench.Host.LookForUnusedModelAsync()).Should().BeNull();
        await _bench.Host.RemoveUnusedModelAsync();

        Directory.GetFiles(elsewhere).Should().HaveCount(2);
        Directory.Delete(Models);
    }

    // It would be fetched into what is being deleted.
    [Fact]
    public async Task While_the_old_model_is_deleted_no_change_begins()
    {
        await _bench.InstalledAsync();
        await ChangedAsync(Own());
        _bench.Host.DismissModelChange();
        _bench.Model.Forgetting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deleting = _bench.Host.RemoveUnusedModelAsync();
        await Wait.Until(() => _bench.Model.Downloads.Count > 0, "the deleting");

        _bench.Host.ChangeModel(null);

        _bench.Host.Current.ModelChange.Should().BeNull();
        _bench.Model.Forgetting.SetResult();
        (await deleting).Should().BeNull();
    }

    // The test caption is there, and the user has pressed Stop.
    [Fact]
    public async Task Stopped_at_the_very_end_the_old_model_stays()
    {
        await _bench.InstalledAsync();
        _bench.Process.Comfy.Answer = (_, workflow) =>
        {
            if (workflow["2"]!["inputs"]!["config_override"] is null) _bench.Host.StopChangingModel();
            return new ComfyAnswer("A house.", null);
        };

        (await ChangedAsync(Own())).Problem.Should().Be("Stopped. The engine keeps the model it had.");

        _bench.Note.IsOwnModel.Should().BeFalse();
    }

    // ---------- thoughts (review round 3) ----------

    // It writes where they begin, so an answer without that is no thought.
    [Fact]
    public async Task A_model_that_thinks_only_sometimes_is_not_held_to_it()
    {
        await _bench.InstalledAsync();
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("<think>Hm, a house.</think>\n\nA house.", null);

        (await ChangedAsync(Own())).Caption.Should().Be("A house.");

        _bench.Host.Current.Installed!.Model.Thinks.Should().BeFalse();
    }

    // The answer was cut off at its longest, and where it began stood in the question.
    [Fact]
    public async Task A_test_caption_that_never_ends_is_a_thought()
    {
        await _bench.InstalledAsync();
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("Okay, one sentence. " + string.Concat(Enumerable.Repeat("Let me look at it again, there is a house and ", 30)), null);

        (await ChangedAsync(Own())).Problem.Should().Be("The engine could not write a test caption with this model." + Kept);
    }

    [Fact]
    public async Task An_installation_notes_that_its_model_thinks_and_the_next_model_starts_anew()
    {
        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("Hm.</think>A house.", null);
        await _bench.InstalledAsync();
        _bench.Note.Thinks.Should().BeTrue();

        _bench.Process.Comfy.Answer = (_, _) => new ComfyAnswer("A house.", null);
        (await ChangedAsync(Own())).Problem.Should().BeNull();
        _bench.Note.Thinks.Should().BeFalse();
    }
}
