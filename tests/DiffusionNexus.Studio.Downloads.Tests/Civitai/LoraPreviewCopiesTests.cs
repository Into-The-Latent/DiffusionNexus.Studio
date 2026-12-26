using System.Collections.Concurrent;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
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
    private const string AskedToWait = "Civitai asked to wait. The LoRA Viewer's pictures are fetched later.";
    private const string ThreeInARow = "Civitai did not send three pictures in a row. The LoRA Viewer's pictures are fetched later.";
    private const string TenGone = "Civitai says ten pictures in a row are gone or too large. The LoRA Viewer's pictures are fetched later.";
    private const string NotKept = "A LoRA picture could not be kept on this PC. Studio tries again later.";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IStudioDatabase> _database = new();
    private readonly LoraFolderChanges _folders = new();
    private readonly FakePictures _pictures;
    private readonly TestLog _log = new();
    private readonly LoraPreviewCopies _copies;
    private DatabaseStatus _status = DatabaseStatus.Ready;

    /// <summary>What happened, in order: "list", "fetch 5".</summary>
    private readonly ConcurrentQueue<string> _calls = new();

    /// <summary>What the library lists; a picture that is kept or noted goes from it, as in the real one.</summary>
    private volatile PictureWithoutCopy[] _missing = [];

    /// <summary>What was noted is due again at once: the library lists it after all the others.</summary>
    private bool _isNotedDue;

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
                _missing = [.. _missing.Where(m => m != picture), .. _isNotedDue ? [picture with { FailedBefore = true }] : Array.Empty<PictureWithoutCopy>()];
                return Task.CompletedTask;
            });

        _copies = new LoraPreviewCopies(_library.Object, _database.Object, _folders, _pictures, _log.For<LoraPreviewCopies>());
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
            "gone: https://image.civitai.com/x/original=true/4.jpeg (why 4)",
            "not-civitai: https://image.civitai.com/x/original=true/3.jpeg (why 3)",
            "too-large: https://image.civitai.com/x/original=true/2.jpeg (why 2)");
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

    // A log must tell a 403 from a 404, and a filter's page from a server that is ill.
    [Fact]
    public async Task TheDetail_SaysWhyAPictureWasNotKept()
    {
        Missing(4, 3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.Refused, 4);
        _pictures.Answer(PreviewFetchOutcome.Failed, 3);
        _pictures.Answers[1] = new PreviewFetch(PreviewFetchOutcome.Fetched, "<html>"u8.ToArray());

        await _copies.RunAsync();

        _noted.Should().Equal((4, "refused"), (3, "not-now"), (1, "not-a-picture"));
        var done = _log.Line("*: done in *");
        done.Message.Should().Contain("(1 kept, 3 could not be fetched)");
        done.Detail!.Split('\n').Should().Equal(
            "refused: https://image.civitai.com/x/original=true/4.jpeg (why 4)",
            "not-now: https://image.civitai.com/x/original=true/3.jpeg (why 3)",
            "not-a-picture: https://image.civitai.com/x/original=true/1.jpeg (What came is not a picture.)");
        _log.NoMessageHolds("why", "refused");
        Warnings.Should().BeEmpty();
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

    // ---------- what ends a pass ----------

    [Fact]
    public async Task WithoutAConnection_ThePictureIsNotedForADay_AndThePassEnds()
    {
        Missing(3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.NoConnection, 3, 2, 1);

        await _copies.RunAsync();

        Fetches.Should().Equal("fetch 3");
        _noted.Should().Equal((3, "not-now"));
        Warnings.Should().ContainSingle().Which.Should().Match<LogLine>(l => l.Message == Unreachable && l.Detail == "why 3");
        var stopped = _log.Line("*: stopped after *");
        stopped.Level.Should().Be(LineLevel.Info);
        stopped.Message.Should().Contain("(1 could not be fetched)");
        stopped.Detail.Should().Be("not-now: https://image.civitai.com/x/original=true/3.jpeg (why 3)");
        _log.NoMessageHolds("image.civitai.com", "why");
    }

    [Fact]
    public async Task A429_ThePictureIsNotedForADay_AndThePassEnds()
    {
        Missing(3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.RateLimited, 2);

        await _copies.RunAsync();

        Fetches.Should().Equal("fetch 3", "fetch 2");
        _saved.Select(s => s.Id).Should().Equal(3);
        _noted.Should().Equal((2, "not-now"));
        Warnings.Should().ContainSingle().Which.Should().Match<LogLine>(l => l.Message == AskedToWait && l.Detail == "why 2");
        _log.Line("*: stopped after *").Message.Should().Contain("(1 kept, 1 could not be fetched)");
    }

    // A filter that answers 403 to everything must not cost the whole library, nor a request for each of its pictures.
    [Fact]
    public async Task ALibraryThatIsRefusedEverywhere_NotesThree_AndEndsThePass()
    {
        int[] all = [.. Enumerable.Range(1, 200).Reverse()];
        Missing(all);
        _pictures.Answer(PreviewFetchOutcome.Refused, all);

        await _copies.RunAsync();

        Fetches.Should().Equal("fetch 200", "fetch 199", "fetch 198");
        _noted.Should().Equal((200, "refused"), (199, "refused"), (198, "refused"));
        Warnings.Should().ContainSingle().Which.Should().Match<LogLine>(l => l.Message == ThreeInARow && l.Detail == "why 200\nwhy 199\nwhy 198");
        _log.Line("*: stopped after *").Message.Should().Contain("(3 could not be fetched)");
    }

    [Fact]
    public async Task ThreePicturesThatAlwaysFail_KeepNothingBehindThem()
    {
        _isNotedDue = true;
        Missing(5, 4, 3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.Failed, 5, 4, 3);

        await _copies.RunAsync();
        _saved.Should().BeEmpty();
        await _copies.RunAsync();

        _saved.Select(s => s.Id).Should().Equal(2, 1);
        Fetches.Should().Equal("fetch 5", "fetch 4", "fetch 3", "fetch 2", "fetch 1", "fetch 5", "fetch 4", "fetch 3");
        Warnings.Should().ContainSingle("the second time it is no news");
    }

    // A server may close the connection for one address alone: what never gets an answer is tried last the next time, as everything that fails.
    [Theory]
    [InlineData(PreviewFetchOutcome.NoConnection)]
    [InlineData(PreviewFetchOutcome.RateLimited)]
    public async Task OnePictureThatNeverGetsAnAnswer_KeepsNothingBehindIt(PreviewFetchOutcome never)
    {
        _isNotedDue = true;
        Missing(5, 4, 3, 2, 1);
        _pictures.Answer(never, 5);

        await _copies.RunAsync();
        await _copies.RunAsync();

        _saved.Select(s => s.Id).Should().Equal(4, 3, 2, 1);
        Fetches.Should().Equal("fetch 5", "fetch 4", "fetch 3", "fetch 2", "fetch 1", "fetch 5");
        Warnings.Should().ContainSingle();
    }

    [Theory]
    [InlineData(PreviewFetchOutcome.NoConnection, 1)]
    [InlineData(PreviewFetchOutcome.RateLimited, 1)]
    [InlineData(PreviewFetchOutcome.Failed, 3)]
    [InlineData(PreviewFetchOutcome.Gone, 10)]
    public async Task ThreeThatFailedBefore_EndThePassWithoutAWarning(PreviewFetchOutcome outcome, int ending)
    {
        int[] all = [.. Enumerable.Range(1, 20)];
        _missing = [.. all.Select(id => Picture(id) with { FailedBefore = true })];
        _pictures.Answer(outcome, all);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(ending);
        Warnings.Should().BeEmpty();
        _log.Line("*: stopped after *").Level.Should().Be(LineLevel.Debug);

        // Nobody was told yet: what is new and ends a pass the same way is said.
        Missing(all);
        await _copies.RunAsync();
        Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task TwoThatFailedBeforeAndOneNewOne_Warn()
    {
        _missing = [Picture(4), Picture(3) with { FailedBefore = true }, Picture(2) with { FailedBefore = true }, Picture(1) with { FailedBefore = true }];
        _pictures.Answer(PreviewFetchOutcome.Failed, 4, 3, 2, 1);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(3);
        Warnings.Should().ContainSingle().Which.Message.Should().Be(ThreeInARow);
    }

    // Another address scheme, say: it must not cost the whole library its next 30 days.
    [Fact]
    public async Task TenGoneInARow_EndThePass_WithAWarning()
    {
        int[] all = [.. Enumerable.Range(1, 30)];
        Missing(all);
        _pictures.Answer(PreviewFetchOutcome.Gone, all);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(10);
        _noted.Should().Equal(all.Take(10).Select(id => (id, "gone")));
        Warnings.Should().ContainSingle().Which.Should().Match<LogLine>(
            l => l.Message == TenGone && l.Detail == string.Join('\n', all.Take(10).Select(id => $"why {id}")));
        var stopped = _log.Line("*: stopped after *");
        stopped.Level.Should().Be(LineLevel.Info);
        stopped.Message.Should().Contain("(10 could not be fetched)");
        _log.NoMessageHolds("why");
    }

    // Review round 3: a picture server that sends every picture whole, not small. Up to 4 MB are read for each: ten, not the library.
    [Fact]
    public async Task TenTooLargeInARow_EndThePass_AsTenGoneDo()
    {
        int[] all = [.. Enumerable.Range(1, 30)];
        Missing(all);
        _pictures.Answer(PreviewFetchOutcome.TooLarge, all);
        _pictures.Answer(PreviewFetchOutcome.Gone, 4, 7);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(10);
        _noted.Select(n => n.Item2).Should().OnlyContain(word => word == "too-large" || word == "gone").And.HaveCount(10);
        Warnings.Should().ContainSingle().Which.Message.Should().Be(TenGone);
    }

    [Fact]
    public async Task AKeptPictureBetweenThem_SetsTheRowOfGoneBack()
    {
        int[] all = [.. Enumerable.Range(1, 19)];
        Missing(all);
        _pictures.Answer(PreviewFetchOutcome.Gone, [.. all.Where(id => id != 10)]);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(19);
        _saved.Select(s => s.Id).Should().Equal(10);
        _log.Line("*: done in *");
        Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task APictureThatFailedBetweenThem_DoesNotSetTheRowOfGoneBack()
    {
        int[] all = [.. Enumerable.Range(1, 19)];
        Missing(all);
        _pictures.Answer(PreviewFetchOutcome.Gone, all);
        _pictures.Answer(PreviewFetchOutcome.Failed, 5);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(11);
        Warnings.Should().ContainSingle().Which.Message.Should().Be(TenGone);
    }

    // Each of these says something about the picture alone, or about nothing outside this PC.
    [Theory]
    [InlineData(PreviewFetchOutcome.Gone)]
    [InlineData(PreviewFetchOutcome.TooLarge)]
    [InlineData(PreviewFetchOutcome.NotCivitai)]
    [InlineData(PreviewFetchOutcome.Fetched)]
    public async Task AGonePictureBetweenTwoThatFailed_SetsTheRowBack(PreviewFetchOutcome between)
    {
        Missing(5, 4, 3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.Failed, 5, 4, 2, 1);
        if (between != PreviewFetchOutcome.Fetched) _pictures.Answer(between, 3);

        await _copies.RunAsync();

        Fetches.Should().HaveCount(5);
        _log.Line("*: done in *");
        Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task ASecondPassThatEndsSo_WarnsNotAgain_WhateverEndsIt()
    {
        Missing(5, 4, 3, 2, 1);
        _pictures.Answer(PreviewFetchOutcome.NoConnection, 5);
        _pictures.Answer(PreviewFetchOutcome.RateLimited, 4);
        _pictures.Answer(PreviewFetchOutcome.Refused, 3, 2, 1);
        await _copies.RunAsync();
        await _copies.RunAsync();
        await _copies.RunAsync();

        Warnings.Should().ContainSingle().Which.Message.Should().Be(Unreachable);
        _log.Log.Lines.Where(l => l.Message.Contains("stopped after")).Select(l => l.Level).Should().Equal(LineLevel.Info, LineLevel.Debug, LineLevel.Debug);
    }

    // A server that answers 404 to everything ends every pass by ten "gone": said once, not at every pass.
    [Fact]
    public async Task TenGoneInARow_PassAfterPass_WarnOnce()
    {
        int[] all = [.. Enumerable.Range(1, 30)];
        _pictures.Answer(PreviewFetchOutcome.Gone, all);
        Missing(all);
        await _copies.RunAsync();
        Missing([.. all.Skip(10)]);
        await _copies.RunAsync();
        Missing([.. all.Skip(20)]);
        await _copies.RunAsync();

        Fetches.Should().HaveCount(30);
        Warnings.Should().ContainSingle().Which.Message.Should().Be(TenGone);
        _log.Log.Lines.Where(l => l.Message.Contains("stopped after")).Select(l => l.Level).Should().Equal(LineLevel.Info, LineLevel.Debug, LineLevel.Debug);
    }

    // Only a picture that came says that all is well again: "gone" is what such a server says to everything.
    [Theory]
    [InlineData(PreviewFetchOutcome.Fetched, true)]
    [InlineData(PreviewFetchOutcome.Gone, false)]
    [InlineData(PreviewFetchOutcome.NotCivitai, false)]
    [InlineData(PreviewFetchOutcome.TooLarge, false)]
    [InlineData(PreviewFetchOutcome.Refused, false)]
    public async Task AfterAPassThatGotAPicture_ItWarnsAgain(PreviewFetchOutcome between, bool warnsAgain)
    {
        _pictures.Answer(PreviewFetchOutcome.NoConnection, 1);
        Missing(1);
        await _copies.RunAsync();

        if (between != PreviewFetchOutcome.Fetched) _pictures.Answer(between, 4);
        Missing(4);
        await _copies.RunAsync();

        Missing(1);
        await _copies.RunAsync();

        Warnings.Should().HaveCount(warnsAgain ? 2 : 1).And.OnlyContain(l => l.Message == Unreachable);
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
        var stopped = _log.Line("*: stopped after *");
        stopped.Message.Should().Contain("1 kept");
        stopped.Level.Should().Be(LineLevel.Debug);
        _log.Line("*: done in *").Message.Should().Contain("3 kept");
        Warnings.Should().BeEmpty();
    }

    // Under a stream of events every pass is followed by another one: each still has to get one picture further.
    [Fact]
    public async Task APassAsksForOnePicture_BeforeItGivesWay()
    {
        Missing(3, 2, 1);
        Task? owed = null;
        _library.Setup(l => l.GetCardPicturesWithoutCopyAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            _calls.Enqueue("list");
            owed ??= _copies.RunAsync();
            return _missing;
        });

        await _copies.RunAsync();
        await owed!;

        _calls.Should().Equal("list", "fetch 3", "list", "fetch 2", "fetch 1");
        _log.Line("*: stopped after *").Level.Should().Be(LineLevel.Debug);
        _log.Line("*: done in *").Message.Should().Contain("2 kept");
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

    // Switching on a LoRA folder makes new cards.
    [Fact]
    public async Task AChangeOfTheLoraFolders_RunsAPass()
    {
        _copies.Start();
        await _copies.RunAsync();
        _calls.Should().NotContain(c => c.StartsWith("fetch"));

        Missing(1);
        _folders.Raise();

        await Wait.Until(() => !_saved.IsEmpty, "the picture of the folder that was switched on");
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
        _folders.Raise();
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
        _folders.Raise();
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
    public async Task Dispose_WhileAnotherPassIsOwed_EndsBoth()
    {
        _pictures.Gate = new TaskCompletionSource().Task;
        Missing(2, 1);
        var pass = _copies.RunAsync();
        await _pictures.Asked;
        var owed = _copies.RunAsync();

        _copies.Dispose();
        await Task.WhenAll(pass, owed).WaitAsync(Wait.Limit);

        _calls.Should().Equal("list", "fetch 2");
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
