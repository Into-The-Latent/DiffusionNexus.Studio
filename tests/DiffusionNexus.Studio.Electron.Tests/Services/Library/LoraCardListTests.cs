using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Library;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Electron.Tests.Support.LoraFixtures;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Library;

/// <summary>
/// The one list of LoRA cards the LoRA Viewer and the search share. The reads run inline here, so a test without a gate
/// needs no waiting; one test uses the real thread pool.
/// </summary>
public class LoraCardListTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly FakeLoraLibrary _library = new() { Cards = [Card(1, "Neon")] };
    private readonly FakeLegacyImportService _import = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly LoraFolderChanges _folders = new();

    private LoraCardList List() => new(_library, _import, _database, _folders, read => read());

    private TaskCompletionSource HoldReads()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.Gate = gate.Task;
        return gate;
    }

    private void EndARun() => _import.Publish(new ImportProgress(ImportPhase.Completed, 1, 1, null));

    private void MakeOutOfDate(string reason)
    {
        switch (reason)
        {
            case "batch": _import.RaiseBatchCommitted(); break;
            case "run end": EndARun(); break;
            case "check": _library.VerifyFilesAsync(null); break;
            case "cleanup": _library.RemoveMissingFilesAsync([1]); break;
            default: throw new ArgumentException(reason);
        }
    }

    [Fact]
    public void Nothing_IsRead_BeforeSomebodyAsks()
    {
        var list = List();

        _import.RaiseBatchCommitted();
        EndARun();
        _library.RaiseCardsChanged();

        _library.CardReads.Should().Be(0);
        list.Current.Should().Be(new LoraCardSnapshot(null, null, false));
    }

    [Fact]
    public async Task TwoReaders_ShareOneRead()
    {
        var gate = HoldReads();
        var list = List();

        var first = list.GetAsync();
        var second = list.GetAsync();
        list.Current.IsReading.Should().BeTrue();
        gate.SetResult();

        (await first.WaitAsync(Patience)).Should().BeSameAs(_library.Cards);
        (await second.WaitAsync(Patience)).Should().BeSameAs(_library.Cards);
        (await list.GetAsync()).Should().BeSameAs(_library.Cards);
        _library.CardReads.Should().Be(1);
        list.Current.Should().Be(new LoraCardSnapshot(_library.Cards, null, false));
    }

    [Fact]
    public async Task OpenedWhileTheLibraryOpens_ReadsOnceReady()
    {
        _database.Status = DatabaseStatus.Opening;
        var list = List();

        var cards = list.GetAsync();
        cards.IsCompleted.Should().BeFalse();
        _library.CardReads.Should().Be(0);

        _database.SetStatus(DatabaseStatus.Ready);

        (await cards.WaitAsync(Patience)).Should().BeSameAs(_library.Cards);
        _library.CardReads.Should().Be(1);
    }

    [Fact]
    public async Task AnUnavailableLibrary_Throws_WithItsReason()
    {
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "disk I/O error";
        var list = List();

        await list.Invoking(l => l.GetAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("disk I/O error");
        list.Current.Error.Should().Be("disk I/O error");
        _library.CardReads.Should().Be(0);
    }

    [Theory]
    [InlineData("batch")]
    [InlineData("run end")]
    [InlineData("check")]
    [InlineData("cleanup")]
    public async Task OutOfDate_ReadsAgain(string reason)
    {
        var list = List();
        await list.GetAsync();
        var marks = 0;
        list.OutOfDate += () => marks++;
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest")];

        MakeOutOfDate(reason);

        marks.Should().Be(1);
        _library.CardReads.Should().Be(2);
        list.Current.Cards.Should().BeSameAs(_library.Cards);
        (await list.GetAsync()).Should().BeSameAs(_library.Cards);
        _library.CardReads.Should().Be(2);
    }

    // #42: the Settings page changed the LoRA folders, so other cards belong to the viewer.
    [Fact]
    public async Task AChangeOfTheLoraFolders_PutsTheCardsOutOfDate()
    {
        var list = List();
        await list.GetAsync();
        var marks = 0;
        list.OutOfDate += () => marks++;
        _library.Cards = [Card(2, "Forest")];

        _folders.Raise();

        marks.Should().Be(1);
        _library.CardReads.Should().Be(2);
        (await list.GetAsync()).Should().BeSameAs(_library.Cards);
    }

    [Fact]
    public async Task AHandlerOfOutOfDate_NeverGetsTheOldCards()
    {
        var list = List();
        var old = await list.GetAsync();
        var gate = HoldReads();
        Task<IReadOnlyList<LoraCard>>? asked = null;
        list.OutOfDate += () => asked = list.GetAsync();
        _library.Cards = [Card(2, "Forest")];

        _library.RaiseCardsChanged();

        asked.Should().NotBeNull();
        asked!.IsCompleted.Should().BeFalse();
        list.Current.Cards.Should().BeSameAs(old, "readers keep the old cards until the new ones are there");
        gate.SetResult();
        (await asked.WaitAsync(Patience)).Should().BeSameAs(_library.Cards);
    }

    [Fact]
    public async Task MarksDuringARead_EndInExactlyOneMore()
    {
        var gate = HoldReads();
        var list = List();
        var first = list.GetAsync();

        _import.RaiseBatchCommitted();
        _import.RaiseBatchCommitted();
        _import.RaiseBatchCommitted();
        var after = list.GetAsync();
        gate.SetResult();

        await first.WaitAsync(Patience);
        await after.WaitAsync(Patience);
        _library.CardReads.Should().Be(2);
        _library.MaxConcurrentCardReads.Should().Be(1);
    }

    // A page opened while an import commits batch after batch must not wait for the import's end.
    [Fact]
    public async Task AReaderDuringEndlessBatches_WaitsForOneReadOnly()
    {
        var gate = HoldReads();
        var list = List();
        var reader = list.GetAsync();

        // The next batch lands while the reader's own read runs, and its follow-up read never ends.
        _import.RaiseBatchCommitted();
        _library.Gate = new TaskCompletionSource().Task;
        gate.SetResult();

        (await reader.WaitAsync(Patience)).Should().BeSameAs(_library.Cards);
    }

    [Fact]
    public async Task AFailedRead_IsRetried_ByTheNextCall_AndByTheNextBatch()
    {
        _library.CardsError = new InvalidOperationException("database is locked");
        var list = List();

        await list.Invoking(l => l.GetAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("database is locked");
        list.Current.Error.Should().Be("database is locked");

        // Asked again, it fails again; a batch meanwhile reads by itself, as an open page expects.
        await list.Invoking(l => l.GetAsync()).Should().ThrowAsync<InvalidOperationException>();
        _library.CardReads.Should().Be(2);
        _library.CardsError = null;
        _import.RaiseBatchCommitted();

        _library.CardReads.Should().Be(3);
        list.Current.Should().Be(new LoraCardSnapshot(_library.Cards, null, false));
    }

    [Fact]
    public async Task ACancelledReader_DoesNotCancelTheRead()
    {
        var gate = HoldReads();
        var list = List();
        using var cts = new CancellationTokenSource();
        var leaving = list.GetAsync(cts.Token);
        var staying = list.GetAsync();

        await cts.CancelAsync();
        await FluentActions.Awaiting(() => leaving).Should().ThrowAsync<OperationCanceledException>();
        gate.SetResult();

        (await staying.WaitAsync(Patience)).Should().BeSameAs(_library.Cards);
        _library.CardReads.Should().Be(1);
    }

    [Fact]
    public async Task Changed_IsRaised_AfterEachChangeOfTheState()
    {
        var gate = HoldReads();
        var list = List();
        var seen = new List<LoraCardSnapshot>();
        list.Changed += () => { lock (seen) seen.Add(list.Current); };

        var cards = list.GetAsync();
        seen.Should().ContainSingle().Which.IsReading.Should().BeTrue();
        gate.SetResult();
        await cards.WaitAsync(Patience);

        SpinWait.SpinUntil(() => { lock (seen) return seen.Count == 2; }, Patience).Should().BeTrue();
        seen[1].Should().Be(new LoraCardSnapshot(_library.Cards, null, false));
    }

    [Fact]
    public async Task AThrowingHandler_DoesNotStopTheOthers()
    {
        var list = List();
        var reached = 0;
        list.Changed += () => throw new InvalidOperationException("handler");
        list.Changed += () => reached++;

        (await list.GetAsync()).Should().BeSameAs(_library.Cards);

        reached.Should().Be(2);
    }

    // SQLite's async calls block their thread: a batch must not read on the import's thread, nor a key on the window's.
    [Fact]
    public async Task TheRead_RunsOnAnotherThreadThanItsCaller()
    {
        var caller = Environment.CurrentManagedThreadId;
        var reading = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callerIsDone = new ManualResetEventSlim();
        var library = new Mock<ILoraLibrary>();
        library.Setup(l => l.GetCardsAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            // Would never end on the caller's own thread.
            reading.SetResult(Environment.CurrentManagedThreadId == caller);
            callerIsDone.Wait(Patience);
            return Task.FromResult<IReadOnlyList<LoraCard>>([]);
        });
        var list = new LoraCardList(library.Object, _import, _database, _folders);

        var cards = list.GetAsync();
        callerIsDone.Set();

        (await reading.Task.WaitAsync(Patience)).Should().BeFalse();
        await cards.WaitAsync(Patience);
    }
}
