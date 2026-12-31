using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.HuggingFace;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Catalog;

public sealed class CaptionModelTests : IDisposable
{
    private const long Gigabyte = 1L << 30;
    private const string Name = "Qwen3-VL-8B-Abliterated-Caption-it";

    private readonly TempFolder _folder = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeHuggingFaceOffers _offers = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly TestLog _log = new();
    private readonly CaptionModel _model;

    public CaptionModelTests()
    {
        _model = new CaptionModel(_downloads, _offers, _settings, _log.For<CaptionModel>());

        // The size in bytes is a number the test can tell apart; the hash is one that looks like it.
        foreach (var (file, size) in new[] { ("Q4_K_M", 4000L), ("Q5_K_M", 5000L), ("Q6_K", 6000L), ("Q8_0", 8000L), ("mmproj-Q8_0", 700L), ("mmproj-f16", 1100L) })
        {
            var parsed = HuggingFaceLink.Parse(Link(file).ToString())!;
            _offers.Answers[Link(file).ToString()] = new HuggingFaceAnswer(new HuggingFaceOffer(parsed, size, new string('a', 64), null), HuggingFaceProblem.None, null);
        }
    }

    public void Dispose() => _folder.Dispose();

    private static Uri Link(string file) => new($"https://huggingface.co/mradermacher/{Name}-GGUF/resolve/main/{Name}.{file}.gguf");

    private static string FileName(string file) => $"{Name}.{file}.gguf";

    private static EngineEntry Entry { get; } = new(new(), null, null, 10, "", [
        new(8, Link("Q4_K_M"), Link("mmproj-Q8_0")), new(12, Link("Q5_K_M"), Link("mmproj-f16")), new(16, Link("Q6_K"), Link("mmproj-f16")),
        new(24, Link("Q8_0"), Link("mmproj-f16")), new(32, Link("Q8_0"), Link("mmproj-f16"))]);

    private string Engine => _folder.At("Engine");

    private string Target => Path.Combine(Engine, "ComfyUI", "models", "LLM");

    private Task<ModelAnswer> LookAsync(double gigabytes = 32) => _model.LookAsync(Entry, (long)(gigabytes * Gigabyte), Engine, default);

    private void ModelFolders(params (string Path, bool Enabled)[] folders) =>
        _settings.Settings = _settings.Settings with
        {
            Imported = ImportedSettings.None with { BaseModelFolders = [.. folders.Select(f => new BaseModelFolderSetting(f.Path, f.Enabled, false))] },
        };

    [Theory]
    [InlineData(7.99, "Q4_K_M", "mmproj-Q8_0")]
    [InlineData(8, "Q4_K_M", "mmproj-Q8_0")]
    [InlineData(10, "Q4_K_M", "mmproj-Q8_0")]
    [InlineData(11.99, "Q5_K_M", "mmproj-f16")]
    [InlineData(12, "Q5_K_M", "mmproj-f16")]
    [InlineData(16, "Q6_K", "mmproj-f16")]
    [InlineData(24, "Q8_0", "mmproj-f16")]
    [InlineData(48, "Q8_0", "mmproj-f16")]
    public async Task The_cards_memory_decides_which_size_is_fetched(double gigabytes, string model, string projector)
    {
        var answer = await LookAsync(gigabytes);

        answer.There.Should().BeNull();
        answer.Problem.Should().BeNull();
        answer.ToFetch.Select(r => r.FileName).Should().Equal(FileName(model), FileName(projector));
        answer.BytesToFetch.Should().Be(answer.ToFetch.Sum(r => r.SizeBytes!.Value)).And.Be(answer.BytesOfAll);
    }

    [Fact]
    public async Task What_is_fetched_goes_into_the_engines_folder_as_a_tool_of_Studios()
    {
        var request = (await LookAsync(24)).ToFetch[0];

        request.Kind.Should().Be(DownloadKind.StudioTool);
        request.TargetDirectory.Should().Be(Target);
        request.AskedBy.Should().Be("Engine");
        request.Url.Should().Be(Link("Q8_0") + "?download=true");
        request.Auth.Should().Be(DownloadAuth.HuggingFace);
        request.SizeBytes.Should().Be(8000);
        request.Sha256.Should().Be(new string('a', 64));
        request.Key.Should().Be($"engine:{Target}:hf:mradermacher/{Name.ToLowerInvariant()}-gguf@main:{FileName("Q8_0")}");
        request.Title.Should().Be("Qwen3-VL 8B caption model");
        (await LookAsync(24)).ToFetch[1].Title.Should().Be("Qwen3-VL 8B caption model, the part that sees");
    }

    [Fact]
    public async Task A_model_in_a_subfolder_of_a_model_folder_is_used_from_there()
    {
        var model = _folder.File($@"Models\Captioning\Qwen\{FileName("Q8_0")}", 8000);
        var projector = _folder.File($@"Models\Captioning\Qwen\{FileName("mmproj-f16")}", 1100);
        ModelFolders((_folder.At("Models"), true));

        var answer = await LookAsync();

        answer.There.Should().Be(new ModelFiles(model, projector));
        answer.ToFetch.Should().BeEmpty();
        answer.BytesOfAll.Should().Be(9100);
        answer.Name.Should().Be($"{Name}.Q8_0");
    }

    [Fact]
    public async Task A_folder_that_is_switched_off_or_not_there_is_not_looked_in()
    {
        _folder.File($@"Off\{FileName("Q8_0")}", 8000);
        ModelFolders((_folder.At("Off"), false), (@"Q:\No such drive\Models", true));

        (await LookAsync()).ToFetch.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_smaller_size_that_is_there_beats_fetching_the_larger_one()
    {
        var model = _folder.File($@"Models\{FileName("Q5_K_M")}", 5000);
        var projector = _folder.File($@"Models\{FileName("mmproj-f16")}", 1100);
        ModelFolders((_folder.At("Models"), true));

        (await LookAsync(32)).There.Should().Be(new ModelFiles(model, projector));
    }

    [Fact]
    public async Task A_size_too_large_for_the_card_is_not_used()
    {
        _folder.File($@"Models\{FileName("Q8_0")}", 8000);
        ModelFolders((_folder.At("Models"), true));

        (await LookAsync(8)).ToFetch.Select(r => r.FileName).Should().Equal(FileName("Q4_K_M"), FileName("mmproj-Q8_0"));
    }

    [Fact]
    public async Task Only_the_missing_one_of_the_two_is_fetched()
    {
        var model = _folder.File($@"Models\{FileName("Q8_0")}", 8000);
        ModelFolders((_folder.At("Models"), true));

        var answer = await LookAsync();

        answer.There.Should().BeNull();
        answer.Model.Should().Be(model);
        answer.ToFetch.Select(r => r.FileName).Should().Equal(FileName("mmproj-f16"));
        (answer.BytesToFetch, answer.BytesOfAll).Should().Be((1100, 9100));
    }

    [Fact]
    public async Task Half_a_file_is_not_the_file()
    {
        _folder.File($@"Models\{FileName("Q8_0")}", 4711);
        ModelFolders((_folder.At("Models"), true));

        (await LookAsync()).ToFetch.Should().HaveCount(2);
    }

    [Fact]
    public async Task When_Hugging_Face_is_silent_the_name_is_enough()
    {
        _offers.Answers.Clear();
        var model = _folder.File($@"Models\{FileName("Q8_0")}", 4711);
        var projector = _folder.File($@"Models\{FileName("mmproj-f16")}", 12);
        ModelFolders((_folder.At("Models"), true));

        var answer = await LookAsync();

        answer.There.Should().Be(new ModelFiles(model, projector));
        answer.BytesOfAll.Should().Be(4723);
    }

    [Fact]
    public async Task When_Hugging_Face_is_silent_and_nothing_is_there_the_answer_says_why()
    {
        foreach (var link in _offers.Answers.Keys.ToList())
            _offers.Answers[link] = new HuggingFaceAnswer(null, HuggingFaceProblem.Failed, HuggingFaceOffers.FailedText);

        var answer = await LookAsync();

        answer.There.Should().BeNull();
        answer.ToFetch.Should().BeEmpty();
        answer.Problem.Should().Be("The caption model cannot be fetched now. Hugging Face could not be reached.");
    }

    [Fact]
    public async Task A_file_the_queue_gave_a_suffix_is_found_in_the_engines_folder()
    {
        _folder.File($@"Engine\ComfyUI\models\LLM\{FileName("Q8_0")}", 4711);
        var model = _folder.File($@"Engine\ComfyUI\models\LLM\{Name}.Q8_0_1.gguf", 8000);
        var projector = _folder.File($@"Engine\ComfyUI\models\LLM\{FileName("mmproj-f16")}", 1100);

        (await LookAsync()).There.Should().Be(new ModelFiles(model, projector));
    }

    [Fact]
    public async Task A_file_with_an_ending_of_the_users_own_is_not_the_model()
    {
        _folder.File($@"Engine\ComfyUI\models\LLM\{Name}.Q8_0_mine.gguf", 8000);

        (await LookAsync()).Model.Should().BeNull();
    }

    // The queue answers with the job it has for a key, and that one goes on into the old folder.
    [Fact]
    public async Task The_same_file_for_an_engine_elsewhere_is_another_download()
    {
        var here = await LookAsync();
        var there = await _model.LookAsync(Entry, 32 * Gigabyte, _folder.At("Another"), default);

        here.FetchModel!.Key.Should().NotBe(there.FetchModel!.Key);
        (await LookAsync()).FetchModel!.Key.Should().Be(here.FetchModel.Key, "a download that was stopped goes on");
    }

    [Fact]
    public async Task What_is_being_fetched_for_an_engine_that_goes_is_paused_and_has_let_go_of_its_file()
    {
        var answer = await LookAsync();
        var path = Path.Combine(Target, FileName("Q8_0"));
        var part = _folder.File($@"Engine\ComfyUI\models\LLM\{FileName("Q8_0")}.part", 100);
        _downloads.Current = _downloads.Current with
        {
            Jobs =
            [
                FakeDownloads.Job(answer.FetchModel!, DownloadState.Running, finalPath: path), FakeDownloads.Job(answer.FetchProjector!),
                FakeDownloads.Job(FakeDownloads.Request(folder: Target)),
            ],
        };
        Task pausing;
        using (new FileStream(part, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            pausing = _model.PauseAsync(Engine, default);
            await Wait.Until(() => _downloads.Calls.Count == 2, "both to be paused");
            pausing.IsCompleted.Should().BeFalse("the transfer still writes");
        }

        await pausing.WaitAsync(Wait.Guard);

        _downloads.Calls.Should().Equal(("Pause", _downloads.Current.Jobs[0].Id), ("Pause", _downloads.Current.Jobs[1].Id));
        _downloads.Starts.Should().Be(1, "after a restart the list has to be read first");
        File.Exists(part).Should().BeTrue();
    }

    // With the real queue; only the bytes are the test's.
    [Fact]
    public async Task A_removal_in_the_middle_of_a_download_gets_the_folder_and_then_the_list()
    {
        var transport = new OpenPart();
        using var queue = new DownloadQueue(transport, _settings, Mock.Of<IApiKeys>(), [], new DownloadsOptions(_folder.At("downloads.json")) { FreeSpace = _ => null });
        var model = new CaptionModel(queue, _offers, _settings);
        await queue.StartAsync();
        await queue.AddAsync((await model.LookAsync(Entry, 32 * Gigabyte, Engine, default)).ToFetch);
        await Wait.Until(() => transport.Open == 2, "both transfers");

        await model.PauseAsync(Engine, default).WaitAsync(Wait.Guard);
        Directory.Move(Engine, $"{Engine}.deleting-1");
        await model.ForgetAsync(Engine, default).WaitAsync(Wait.Guard);

        queue.Current.Jobs.Should().BeEmpty();
        Directory.Exists(Engine).Should().BeFalse();
    }

    /// <summary>Has its part open like the real one, until it is cancelled and a moment longer.</summary>
    private sealed class OpenPart : IFileTransport
    {
        private int _open;

        public int Open => Volatile.Read(ref _open);

        public async Task<TransportResult> FetchAsync(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.DestinationPath)!);
            await using var part = new FileStream($"{request.DestinationPath}.part", FileMode.Create, FileAccess.Write, FileShare.None);
            Interlocked.Increment(ref _open);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            finally
            {
                await Task.Delay(300, CancellationToken.None);
            }

            throw new InvalidOperationException("It is always cancelled.");
        }

        public void DeletePartial(string destinationPath) => File.Exists($"{destinationPath}.part").Should().BeFalse("it went with the folder");

        public long PartialBytes(string destinationPath) => 0;
    }

    [Fact]
    public async Task What_was_fetched_for_an_engine_that_goes_leaves_the_list_and_nothing_else_does()
    {
        var answer = await LookAsync();
        var elsewhere = await _model.LookAsync(Entry, 32 * Gigabyte, _folder.At("Engine2"), default);
        _downloads.Current = _downloads.Current with
        {
            Jobs =
            [
                FakeDownloads.Job(answer.FetchModel!, DownloadState.Paused), FakeDownloads.Job(answer.FetchProjector!, DownloadState.Done),
                FakeDownloads.Job(elsewhere.FetchModel!), FakeDownloads.Job(FakeDownloads.Request(folder: Target)),
            ],
        };

        await _model.ForgetAsync(Engine, default);

        _downloads.Calls.Should().Equal(("Remove", _downloads.Current.Jobs[0].Id), ("Remove", _downloads.Current.Jobs[1].Id));
        _downloads.Starts.Should().Be(1, "after a restart the list has to be read first");
    }

    [Fact]
    public async Task What_the_queue_has_fetched_for_an_engine_is_known()
    {
        var answer = await LookAsync();
        var elsewhere = await _model.LookAsync(Entry, 32 * Gigabyte, _folder.At("Engine2"), default);
        var path = Path.Combine(Target, FileName("Q8_0"));
        _downloads.Current = _downloads.Current with
        {
            Jobs =
            [
                FakeDownloads.Job(answer.FetchModel!, DownloadState.Done, finalPath: path), FakeDownloads.Job(answer.FetchProjector!, DownloadState.Paused, finalPath: path + "2"),
                FakeDownloads.Job(elsewhere.FetchModel!, DownloadState.Done, finalPath: path + "3"),
                FakeDownloads.Job(FakeDownloads.Request(folder: Target), DownloadState.Done, finalPath: path + "4"),
            ],
        };

        (await _model.ArrivedAsync(Engine, default)).Should().Equal(path);

        _downloads.Starts.Should().Be(1, "after a restart the list has to be read first");
    }

    [Fact]
    public async Task What_is_there_is_not_fetched()
    {
        var there = new ModelFiles(_folder.File("a.gguf"), _folder.File("b.gguf"));

        (await _model.FetchAsync(new ModelAnswer(there.Model, there.Projector, null, null, 20, "a", null), (_, _) => { }, default)).Should().Be(there);

        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public async Task Fetching_waits_for_both_and_says_how_far_it_is()
    {
        var answer = await LookAsync();
        var seen = new List<(long, long)>();
        var fetching = _model.FetchAsync(answer, (done, all) => { lock (seen) seen.Add((done, all)); }, default);
        await Wait.Until(() => _downloads.Added.Count == 1 && _downloads.ChangedListeners == 1, "the queue");

        Move(0, DownloadState.Running, 2000);
        _downloads.RaiseProgressed();
        await Wait.Until(() => { lock (seen) return seen.Contains((2000, 9100)); }, "the progress");
        fetching.IsCompleted.Should().BeFalse();

        var model = _folder.File("m.gguf", 8000);
        var projector = _folder.File("p.gguf", 1100);
        Move(0, DownloadState.Done, 8000, model);
        Move(1, DownloadState.Done, 1100, projector);
        _downloads.RaiseChanged();

        (await fetching.WaitAsync(Wait.Guard)).Should().Be(new ModelFiles(model, projector));
        _downloads.ChangedListeners.Should().Be(0);
        _log.Line("Fetching the caption model: started").Detail.Should().Contain(FileName("Q8_0"));
        _log.Line("Fetching the caption model: done in*");
        _log.NoMessageHolds("Qwen", _folder.Path);
    }

    [Fact]
    public async Task One_that_was_paused_goes_on_because_it_is_asked_for_again()
    {
        _downloads.OnResume = _ =>
        {
            for (var i = 0; i < 2; i++) Move(i, DownloadState.Done, 1, _folder.File($"{i}.gguf"));
        };

        await _model.FetchAsync(await LookAsync(), (_, _) => { }, default).WaitAsync(Wait.Guard);

        _downloads.Calls.Should().OnlyContain(c => c.Call == "Resume").And.HaveCount(2);
    }

    [Fact]
    public async Task A_stop_pauses_what_is_still_being_fetched()
    {
        using var stop = new CancellationTokenSource();
        var fetching = _model.FetchAsync(await LookAsync(), (_, _) => { }, stop.Token);
        await Wait.Until(() => _downloads.Calls.Count == 2, "the queue");

        stop.Cancel();

        await fetching.Invoking(f => f.WaitAsync(Wait.Guard)).Should().ThrowAsync<OperationCanceledException>();
        _downloads.Calls.Count(c => c.Call == "Pause").Should().Be(2);
        _log.Line("Fetching the caption model: stopped after*");
    }

    [Theory]
    [InlineData(DownloadState.Failed, false, "The caption model could not be downloaded. The Downloads panel says why.")]
    [InlineData(DownloadState.Paused, false, "The download of the caption model is paused.")]
    [InlineData(DownloadState.Queued, true, "All downloads are paused. Continue them, then try again.")]
    public async Task What_does_not_arrive_is_a_sentence(DownloadState state, bool allPaused, string sentence)
    {
        var fetching = _model.FetchAsync(await LookAsync(), (_, _) => { }, default);
        await Wait.Until(() => _downloads.Calls.Count == 2, "the queue");

        Move(1, state, 5);
        _downloads.Current = _downloads.Current with { AllPaused = allPaused };
        _downloads.RaiseChanged();

        (await fetching.Invoking(f => f.WaitAsync(Wait.Guard)).Should().ThrowAsync<EngineProblemException>()).WithMessage(sentence);
    }

    [Fact]
    public async Task One_that_was_taken_from_the_list_was_cancelled_unless_its_file_is_there()
    {
        var answer = await LookAsync();
        var fetching = _model.FetchAsync(answer, (_, _) => { }, default);
        await Wait.Until(() => _downloads.Calls.Count == 2, "the queue");

        // "Clear list" after both had arrived.
        var model = _folder.File($@"Engine\ComfyUI\models\LLM\{FileName("Q8_0")}", 8000);
        var projector = _folder.File($@"Engine\ComfyUI\models\LLM\{FileName("mmproj-f16")}", 1100);
        _downloads.Current = DownloadsSnapshot.Empty;
        _downloads.RaiseChanged();
        (await fetching.WaitAsync(Wait.Guard)).Should().Be(new ModelFiles(model, projector));

        File.Delete(projector);
        fetching = _model.FetchAsync(answer, (_, _) => { }, default);
        await Wait.Until(() => _downloads.Calls.Count >= 4, "the queue");
        _downloads.Current = DownloadsSnapshot.Empty;
        _downloads.RaiseChanged();
        (await fetching.Invoking(f => f.WaitAsync(Wait.Guard)).Should().ThrowAsync<EngineProblemException>())
            .WithMessage("The download of the caption model was cancelled.");
    }

    private void Move(int index, DownloadState state, long done, string? path = null)
    {
        var jobs = _downloads.Current.Jobs.ToArray();
        jobs[index] = jobs[index] with { State = state, BytesDone = done, FinalPath = path };
        _downloads.Current = _downloads.Current with { Jobs = jobs };
    }
}
