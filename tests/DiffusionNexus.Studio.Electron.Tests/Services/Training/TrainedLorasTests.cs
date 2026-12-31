using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Training;

/// <summary>A saved step of a training becomes one of the user's LoRAs: copy, picture, library, note, in this order.</summary>
public sealed class TrainedLorasTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioDatabase _database = new() { Status = DatabaseStatus.Ready };
    private readonly TestLog _log = new();
    private readonly string _version;
    private readonly string _output;
    private readonly string _loras;
    private readonly StartedTraining _training;

    public TrainedLorasTests()
    {
        _fixture.Picture(@"Robot\V1\a.png");
        _version = _fixture.PathOf("Robot", "V1");
        _output = Path.Combine(_fixture.Other, "output", "Robot_V1");
        _loras = Path.Combine(_fixture.Other, "loras");
        _training = new StartedTraining("id", "Robot_V1", DateTime.UtcNow, "old", _output);
        TrainingFile.Add(_version, _training);
    }

    public void Dispose() => _fixture.Dispose();

    private TrainedLoras Service() => new(_library, _database, TimeProvider.System, _log.For<TrainedLoras>());

    private HomeOrder Order(int? step = null, bool byBaseModel = true, bool isNsfw = false, string trigger = "sks") => new(
        _version, _training, new SavedStep(step, [MadeLora.Save(_output, step is null ? "Robot_V1" : $"Robot_V1_{step:D9}")], []), MadeLora.Sample(_output, step ?? 9, 0),
        "Robot", trigger, "Flux.1 D", _loras, byBaseModel, isNsfw);

    private string[] There() => Directory.Exists(_loras) ? [.. Directory.GetFiles(_loras, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_loras, f)).Order(StringComparer.Ordinal)] : [];

    [Fact]
    public async Task AStep_IsCopied_AndTheLibraryAndTheDatasetKnowIt()
    {
        var outcome = await Service().AddAsync(Order(2500), null);

        var file = Path.Combine(_loras, "Flux.1 D", "Robot_2500.safetensors");
        outcome.Should().Be(new HomeOutcome(file, null));
        There().Should().Equal(@"Flux.1 D\Robot_2500.preview.jpg", @"Flux.1 D\Robot_2500.safetensors");
        var lora = _library.Own.Should().ContainSingle().Subject;
        (lora.Name, lora.VersionName, lora.BaseModel, lora.IsNsfw).Should().Be(("Robot", "Step 2,500", "Flux.1 D", false));
        lora.TriggerWords.Should().Equal("sks");
        lora.Files.Select(f => f.Path).Should().Equal(file);
        lora.Picture.Should().Be(new OwnLoraPicture(Path.Combine(_loras, "Flux.1 D", "Robot_2500.preview.jpg"), 8, 12));
        TrainingFile.Read(_version).Trainings.Single().Added.Should().Equal(new AddedLora(2500, file));
        _log.NoMessageHolds("Robot", "2500", _loras);
        _log.Line("Adding a trained LoRA to the library: done*").Detail.Should().Contain("Robot");
    }

    [Fact]
    public async Task TheLastStep_HasTheNameAlone()
    {
        await Service().AddAsync(Order(byBaseModel: false, isNsfw: true, trigger: ""), null);

        There().Should().Equal("Robot.preview.jpg", "Robot.safetensors");
        var lora = _library.Own.Single();
        (lora.VersionName, lora.IsNsfw, lora.TriggerWords.Count).Should().Be(("Last step", true, 0));
    }

    // Nothing is copied that no row will name.
    [Theory]
    [InlineData(DatabaseStatus.Opening, "Studio's library is still opening. Try again in a moment.")]
    [InlineData(DatabaseStatus.Unavailable, "Studio's library could not be opened, so it cannot take the LoRA.")]
    public async Task WithoutTheLibrary_NothingIsCopied(DatabaseStatus status, string says)
    {
        _database.Status = status;

        (await Service().AddAsync(Order(), null)).Should().Be(new HomeOutcome(null, says));

        There().Should().BeEmpty();
    }

    [Fact]
    public async Task WhenTheLibraryRefuses_TheCopiesAreTakenBack()
    {
        _library.AddError = new InvalidOperationException("database is locked");

        var outcome = await Service().AddAsync(Order(), null);

        outcome.Should().Be(new HomeOutcome(null, "Studio's library could not take the LoRA, so it was not added. The Console says why."));
        There().Should().BeEmpty();
        TrainingFile.Read(_version).Trainings.Single().Added.Should().BeEmpty();
    }

    [Fact]
    public async Task AFileThatIsGone_IsSaid()
    {
        var order = Order(250);
        File.Delete(order.Step.Files[0]);

        (await Service().AddAsync(order, null)).Problem.Should().Contain("is not there any more");

        _library.Own.Should().BeEmpty();
    }

    // The LoRA is the user's by then.
    [Fact]
    public async Task WhenItCannotBeNoted_TheLoraStays()
    {
        using var held = File.Open(Path.Combine(_version, TrainingFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

        var outcome = await Service().AddAsync(Order(), null);

        outcome.File.Should().NotBeNull();
        outcome.Problem.Should().StartWith("The LoRA was added, but its dataset does not know it: ");
        There().Should().HaveCount(2);
    }

    [Fact]
    public async Task ACancel_LeavesNothing()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await FluentActions.Invoking(() => Service().AddAsync(Order(), null, cancel.Token)).Should().ThrowAsync<OperationCanceledException>();

        There().Should().BeEmpty();
        _library.Own.Should().BeEmpty();
    }

    // Once the files are there the library is asked, whatever is clicked meanwhile.
    [Fact]
    public async Task ACancelThatComesTooLate_ChangesNothing()
    {
        using var cancel = new CancellationTokenSource();
        var gate = new TaskCompletionSource();
        _library.BeforeOwn = gate.Task;
        var add = Service().AddAsync(Order(), null, cancel.Token);
        await Wait.Until(() => _library.Own.Count == 1, "the library to be asked");

        cancel.Cancel();
        gate.SetResult();

        (await add).File.Should().NotBeNull();
        _library.OwnTokens.Should().OnlyContain(t => !t.CanBeCanceled);
    }

    // A page asks for it, and gigabytes are hashed.
    [Fact]
    public async Task NothingOfIt_RunsOnTheCallersThread()
    {
        var onThePage = new System.Collections.Concurrent.ConcurrentBag<bool>();
        void Note() => onThePage.Add(SynchronizationContext.Current is APage);
        _library.OnOwn = Note;
        var (order, service, page) = (Order(), Service(), new APage());
        var done = new TaskCompletionSource<HomeOutcome>();

        page.Post(async _ => done.SetResult(await service.AddAsync(order, new Told(Note))), null);

        (await done.Task).File.Should().NotBeNull();
        onThePage.Should().HaveCountGreaterThan(1).And.NotContain(true);
    }

    // What awaits on it goes on with it, as in a window.
    private sealed class APage : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => ThreadPool.QueueUserWorkItem(_ =>
        {
            SetSynchronizationContext(this);
            d(state);
            SetSynchronizationContext(null);
        });
    }

    private sealed class Told(Action tell) : IProgress<FileProgress>
    {
        public void Report(FileProgress value) => tell();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APictureThatCannotBeTaken_IsSaid(bool isGone)
    {
        var order = Order();
        if (isGone) File.Delete(order.Picture!);
        else File.WriteAllText(order.Picture!, "no picture");

        var outcome = await Service().AddAsync(order, null);

        outcome.File.Should().NotBeNull();
        outcome.Problem.Should().Be("The LoRA was added without its picture. The Console says why.");
        _library.Own.Single().Picture.Should().BeNull();
        There().Should().ContainSingle("a file nobody can read is not put beside the LoRA");
        _log.Line("The picture of a trained LoRA could not be taken").Detail.Should().Contain(Path.GetFileName(order.Picture!));
        _log.NoMessageHolds("Robot", _loras);
    }

    // Review round 2: copying gigabytes takes a while, and another window or the old app may mark it meanwhile.
    [Theory]
    [InlineData("""{ "VersionNsfwFlags": { "1": true } }""", true)]
    [InlineData("{ damaged", true)]
    [InlineData("""{ "VersionNsfwFlags": { "2": true } }""", false)]
    public async Task TheMark_IsTheOneOfTheEnd(string settings, bool isNsfw)
    {
        await Service().AddAsync(Order(), new Told(() => _fixture.Settings("Robot", settings)));

        _library.Own.Single().IsNsfw.Should().Be(isNsfw);
    }

    [Fact]
    public async Task ALoraFolderWithOtherSlashes_IsTheSameFolder()
    {
        var outcome = await Service().AddAsync(Order(byBaseModel: false) with { LoraFolder = _loras.Replace('\\', '/') + "/" }, null);

        outcome.File.Should().Be(Path.Combine(_loras, "Robot.safetensors"));
    }

    // Two windows, or an impatient hand.
    [Fact]
    public async Task TheSameStepTwiceAtOnce_IsOneFile()
    {
        var (service, order) = (Service(), Order());

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => service.AddAsync(order, null))));

        outcomes.Select(o => o.File).Distinct().Should().ContainSingle();
        There().Should().HaveCount(2);
        TrainingFile.Read(_version).Trainings.Single().Added.Should().ContainSingle();
    }
}
