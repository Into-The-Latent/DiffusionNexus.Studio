using System.Collections.Concurrent;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>
/// The service that fetches the cards' pictures (#51): what a pass does with each answer, when it ends, when the next one runs, and what the log
/// says. The library and Civitai's pictures are fakes: nothing is asked of the network, nothing is written to disk.
/// </summary>
public sealed class LoraPreviewCopiesTests : IDisposable
{
    private const string Unreachable = "Civitai's pictures could not be reached. The LoRA Viewer's pictures are fetched later.";
    private const string NotKept = "A LoRA picture could not be kept on this PC. Studio tries again later.";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IStudioDatabase> _database = new();
    private readonly FakePictures _pictures;
    private readonly TestLog _log = new();
    private readonly LoraPreviewCopies _copies;
    private DatabaseStatus _status = DatabaseStatus.Ready;

    /// <summary>What happened, in order: "list", "fetch 5".</summary>
    private readonly ConcurrentQueue<string> _calls = new();

    /// <summary>What the library lists; a picture that is kept or noted goes from it, as in the real one.</summary>
    private volatile PictureWithoutCopy[] _missing = [];

    private readonly ConcurrentQueue<(int Id, byte[] Bytes, PreviewPictureType Type)> _saved = new();
    private readonly ConcurrentQueue<(int Id, string Word)> _noted = new();
    private Func<PictureWithoutCopy, bool> _onSave = _ => true;

    public LoraPreviewCopiesTests()
    {
        _pictures = new FakePictures(_calls);
        _database.SetupGet(d => d.Status).Returns(() => _status);
        _library.Setup(l => l.GetCardPicturesWithoutCopyAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => { _calls.Enqueue("list"); return _missing; });
        _library.Setup(l => l.SavePictureCopyAsync(
                It.IsAny<PictureWithoutCopy>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<PreviewPictureType>(), It.IsAny<CancellationToken>()))
            .Returns((PictureWithoutCopy picture, ReadOnlyMemory<byte> bytes, PreviewPictureType type, CancellationToken _) => Task.Run(() =>
            {
                if (!_onSave(picture)) return false;
                _saved.Enqueue((picture.PictureId, bytes.ToArray(), type));
                _missing = [.. _missing.Where(m => m != picture)];
                return true;
            }));
        _library.Setup(l => l.NotePictureCopyFailedAsync(It.IsAny<PictureWithoutCopy>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((PictureWithoutCopy picture, string word, CancellationToken _) =>
            {
                _noted.Enqueue((picture.PictureId, word));
                _missing = [.. _missing.Where(m => m != picture)];
                return Task.CompletedTask;
            });

        _copies = new LoraPreviewCopies(_library.Object, _database.Object, _pictures, _log.For<LoraPreviewCopies>());
    }

    public void Dispose() => _copies.Dispose();

    private static PictureWithoutCopy Picture(int id) => new(id, $"https://image.civitai.com/x/original=true/{id}.jpeg?token=secret", IsVideo: false);

    private void Missing(params int[] ids) => _missing = [.. ids.Select(Picture)];

    private string[] Fetches => [.. _calls.Where(c => c.StartsWith("fetch"))];

    private LogLine[] Warnings => [.. _log.Log.Lines.Where(l => l.Level == LineLevel.Warning)];

    /// <summary>Civitai's pictures as the test sets them, by the picture's id; without an entry a small JPEG.</summary>
    private sealed class FakePictures(ConcurrentQueue<string> calls) : ICivitaiPreviewPictures
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentDictionary<int, PreviewFetch> Answers { get; } = new();

        /// <summary>When set, a fetch waits for it; its token ends the wait, as it ends the real one.</summary>
        public Task? Gate { get; set; }

        /// <summary>The first fetch has begun.</summary>
        public Task Asked => _asked.Task.WaitAsync(Wait.Limit);

        public void Answer(PreviewFetchOutcome outcome, params int[] ids)
        {
            foreach (var id in ids) Answers[id] = new PreviewFetch(outcome, Reason: $"why {id}");
        }

        public async Task<PreviewFetch> FetchAsync(string pictureUrl, bool isVideo, CancellationToken ct = default)
        {
            var id = int.Parse(Path.GetFileNameWithoutExtension(new Uri(pictureUrl).AbsolutePath));
            calls.Enqueue($"fetch {id}{(isVideo ? " video" : null)}");
            _asked.TrySetResult();
            if (Gate is { } gate) await gate.WaitAsync(ct);

            return Answers.GetValueOrDefault(id) ?? new PreviewFetch(PreviewFetchOutcome.Fetched, Jpeg);
        }
    }

    // ---------- one pass ----------

    [Fact]
    public async Task APass_KeepsEveryPictureTheLibraryLists()
    {
        _missing = [Picture(2) with { IsVideo = true }, Picture(1)];

        await _copies.RunAsync();

        _calls.Should().Equal("list", "fetch 2 video", "fetch 1");
        _saved.Select(s => (s.Id, s.Type.Extension)).Should().Equal((2, "jpg"), (1, "jpg"));
        _saved.Should().OnlyContain(s => s.Bytes.SequenceEqual(Jpeg));
        _log.Messages.Should().HaveCount(2);
        _log.Line("*: started");
        _log.Line("*: done in *").Message.Should().Contain("2 kept").And.NotContain("could not");
    }

    [Fact]
    public async Task NothingToDo_WritesNoLineAtInfo()
    {
        await _copies.RunAsync();

        _calls.Should().Equal("list");
        _log.Log.Lines.Should().NotContain(l => l.Level != LineLevel.Debug);
    }

    [Fact]
    public async Task WhileTheLibraryOpens_APassDoesNothing()
    {
        Missing(1);
        _status = DatabaseStatus.Opening;

        await _copies.RunAsync();

        _calls.Should().BeEmpty();
        _log.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task AGonePicture_IsNoted_AndThePassGoesOn()
    {
        Missing(4, 3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.Gone, 4);
        _pictures.Answer(PreviewFetchOutcome.NotCivitai, 3);
        _pictures.Answer(PreviewFetchOutcome.TooLarge, 2);

        await _copies.RunAsync();

        _noted.Should().Equal((4, "gone"), (3, "not-civitai"), (2, "too-large"));
        _saved.Select(s => s.Id).Should().Equal(1);
        var done = _log.Line("*: done in *");
        done.Message.Should().Contain("1 kept, 3 could not be fetched");
        done.Detail!.Split('\n').Should().Equal(
            "gone: https://image.civitai.com/x/original=true/4.jpeg",
            "not-civitai: https://image.civitai.com/x/original=true/3.jpeg",
            "too-large: https://image.civitai.com/x/original=true/2.jpeg");
        _log.NoMessageHolds("image.civitai.com", "4.jpeg", "3.jpeg", "2.jpeg");
        _log.Log.Lines.Should().NotContain(l => l.Detail != null && l.Detail.Contains("secret"));
        Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task AnAnswerThatIsNoPicture_IsNotedAndNotStored()
    {
        Missing(1);
        _pictures.Answers[1] = new PreviewFetch(PreviewFetchOutcome.Fetched, "<html>"u8.ToArray());

        await _copies.RunAsync();

        _noted.Should().Equal((1, "not-a-picture"));
        _library.Verify(l => l.SavePictureCopyAsync(
            It.IsAny<PictureWithoutCopy>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<PreviewPictureType>(), It.IsAny<CancellationToken>()), Times.Never);
        _log.Line("*: done in *").Message.Should().Contain("1 could not be fetched");
    }

    [Fact]
    public async Task ASaveThatSaysFalse_IsNotCounted_AndThePassGoesOn()
    {
        Missing(2, 1);
        _onSave = picture => picture.PictureId != 2;

        await _copies.RunAsync();

        Fetches.Should().Equal("fetch 2", "fetch 1");
        _noted.Should().BeEmpty();
        _log.Line("*: done in *").Message.Should().Contain("(1 kept)");
    }

    // ---------- no connection ----------

    [Fact]
    public async Task APassWithoutAConnection_EndsAfterThree_AndNotesNothing()
    {
        Missing(5, 4, 3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.NoConnection, 5, 4, 3, 2, 1);

        await _copies.RunAsync();

        Fetches.Should().Equal("fetch 5", "fetch 4", "fetch 3");
        _noted.Should().BeEmpty();
        Warnings.Should().ContainSingle().Which.Should().Match<LogLine>(l => l.Message == Unreachable && l.Detail == "why 3");
        _log.Line("*: stopped after *");
        _log.NoMessageHolds("image.civitai.com", "why");
    }

    [Fact]
    public async Task ASecondPassWithoutAConnection_WarnsNotAgain()
    {
        Missing(3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.NoConnection, 3, 2, 1);

        await _copies.RunAsync();
        await _copies.RunAsync();

        Fetches.Should().HaveCount(6);
        Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task AfterAPassThatReachedCivitai_ItWarnsAgain()
    {
        Missing(3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.NoConnection, 3, 2, 1);
        await _copies.RunAsync();

        Missing(4);
        await _copies.RunAsync();
        _saved.Select(s => s.Id).Should().Equal(4);

        Missing(3, 2, 1);
        await _copies.RunAsync();

        Warnings.Should().HaveCount(2).And.OnlyContain(l => l.Message == Unreachable);
    }

    [Fact]
    public async Task TwoUnreachable_ThenOneFetched_ThenTwoUnreachable_GoesOn()
    {
        Missing(5, 4, 3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.NoConnection, 5, 4, 2, 1);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(5);
        _saved.Select(s => s.Id).Should().Equal(3);
        _noted.Should().BeEmpty();
        Warnings.Should().BeEmpty();
        _log.Line("*: done in *").Message.Should().Contain("1 kept, 4 could not be reached");
    }

    // ---------- the library ----------

    [Fact]
    public async Task ASaveThatThrows_EndsThePass_WithOneWarning()
    {
        Missing(2, 1);
        _onSave = _ => throw new IOException(@"no space on X:\Fixture");

        await _copies.RunAsync();

        Fetches.Should().Equal("fetch 2");
        _noted.Should().BeEmpty();
        Warnings.Should().ContainSingle().Which.Message.Should().Be(NotKept);
        Warnings[0].Detail.Should().Contain(@"no space on X:\Fixture");
        _log.NoMessageHolds("no space");

        // The disk is still full with the next change of the cards.
        await _copies.RunAsync();
        Fetches.Should().HaveCount(2);
        Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task AListThatCannotBeRead_EndsThePass_WithOneWarning()
    {
        _library.Setup(l => l.GetCardPicturesWithoutCopyAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("the library is busy"));

        await _copies.RunAsync();
        await _copies.RunAsync();

        Warnings.Should().ContainSingle().Which.Message.Should().Be(NotKept);
    }

    [Fact]
    public async Task TheLibraryClosingDuringAPass_EndsItQuietly()
    {
        Missing(2, 1);
        _onSave = _ => throw new LibraryNotOpenException("Studio's library is still opening.");

        await _copies.RunAsync();

        Fetches.Should().Equal("fetch 2");
        _noted.Should().BeEmpty();
        Warnings.Should().BeEmpty();
    }

    // ---------- when a pass runs ----------

    [Fact]
    public async Task APassGivesWayToTheOneThatIsOwed()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pictures.Gate = gate.Task;
        Missing(3, 2, 1);
        _copies.Start();
        await _pictures.Asked;

        // A LoRA arrives while the first picture is on its way.
        _missing = [Picture(9), .. _missing];
        _library.Raise(l => l.CardsChanged += null);
        var owed = _copies.RunAsync();
        gate.SetResult();
        await owed;

        _calls.Should().Equal("list", "fetch 3", "list", "fetch 9", "fetch 2", "fetch 1");
        _log.Line("*: stopped after *").Message.Should().Contain("1 kept");
        _log.Line("*: done in *").Message.Should().Contain("3 kept");
        Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_RunsAPassNow_AndOneWhenTheLibraryOpens()
    {
        Missing(1);
        _status = DatabaseStatus.Opening;
        _copies.Start();
        await _copies.RunAsync();
        _calls.Should().BeEmpty();

        _status = DatabaseStatus.Ready;
        _database.Raise(d => d.Changed += null);

        await Wait.Until(() => !_saved.IsEmpty, "the picture to be kept once the library is open");
    }

    [Fact]
    public async Task Start_WithAnOpenLibrary_RunsAPassNow()
    {
        Missing(1);

        _copies.Start();

        await Wait.Until(() => !_saved.IsEmpty, "the picture to be kept");
    }

    [Fact]
    public async Task Start_Twice_SubscribesOnce()
    {
        _copies.Start();
        _copies.Start();
        await _copies.RunAsync();

        _library.VerifyAdd(l => l.CardsChanged += It.IsAny<Action>(), Times.Once);
        _database.VerifyAdd(d => d.Changed += It.IsAny<Action>(), Times.Once);
    }

    [Fact]
    public async Task WithoutStart_AChangeOfTheCards_RunsNothing()
    {
        Missing(1);

        _library.VerifyAdd(l => l.CardsChanged += It.IsAny<Action>(), Times.Never);
        _database.VerifyAdd(d => d.Changed += It.IsAny<Action>(), Times.Never);
        _library.Raise(l => l.CardsChanged += null);
        _calls.Should().BeEmpty();

        // Only who asks gets a pass, and it is the first one.
        await _copies.RunAsync();
        _calls.Should().Equal("list", "fetch 1");
    }

    [Fact]
    public async Task AfterDispose_NothingRuns()
    {
        Missing(1);
        _status = DatabaseStatus.Opening;
        _copies.Start();
        await _copies.RunAsync();

        _copies.Dispose();
        _status = DatabaseStatus.Ready;
        _database.Raise(d => d.Changed += null);
        _library.Raise(l => l.CardsChanged += null);
        _copies.Start();
        await _copies.RunAsync();

        _calls.Should().BeEmpty();
        _library.VerifyRemove(l => l.CardsChanged -= It.IsAny<Action>(), Times.Once);
        _database.VerifyRemove(d => d.Changed -= It.IsAny<Action>(), Times.Once);
    }

    [Fact]
    public async Task Dispose_EndsAPassThatRuns_Quietly()
    {
        _pictures.Gate = new TaskCompletionSource().Task;
        Missing(2, 1);
        var pass = _copies.RunAsync();
        await _pictures.Asked;

        _copies.Dispose();
        await pass.WaitAsync(Wait.Limit);

        Fetches.Should().Equal("fetch 2");
        _saved.Should().BeEmpty();
        _noted.Should().BeEmpty();
        Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task WhoeverWaits_CanStopWaiting_AndThePassGoesOn()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pictures.Gate = gate.Task;
        Missing(1);
        using var stop = new CancellationTokenSource();
        var waiting = _copies.RunAsync(stop.Token);
        await _pictures.Asked;

        await stop.CancelAsync();
        await waiting.Invoking(w => w).Should().ThrowAsync<OperationCanceledException>();
        gate.SetResult();

        await Wait.Until(() => !_saved.IsEmpty, "the picture to be kept all the same");
    }
}
