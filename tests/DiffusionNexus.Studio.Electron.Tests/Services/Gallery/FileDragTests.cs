using DiffusionNexus.Studio.Electron.Services.Gallery;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>What Electron is asked for (#81). <b>Nothing here starts a drag:</b> the mouse belongs to whoever sits at this PC.</summary>
public class FileDragTests
{
    private static readonly byte[] Picture = [0x89, 0x50, 0xFF];
    private readonly List<(string[] Files, string Picture)> _calls = [];

    private ElectronFileDrag Drag(bool hasWindow = true, bool isButtonDown = true) =>
        new(() => hasWindow, () => { _asked++; return isButtonDown; }, (files, picture) => _calls.Add((files, picture)));

    // How often the mouse was asked for.
    private int _asked;

    [Fact]
    public void TheCall_GetsThePathsInTheirOrder_AndThePictureAsADataUrl()
    {
        string[] files = [@"D:\b ä.png", @"C:\a.png", @"C:\c.mp4"];

        Drag().Start(files, Picture).Should().Be(FileDragResult.Started);

        var call = _calls.Should().ContainSingle().Subject;
        call.Files.Should().Equal(files);
        call.Picture.Should().Be("data:image/png;base64,iVD/");
    }

    // A build for Electron that runs without it (a check in a headless browser) reaches nobody's desktop.
    [Fact]
    public void WithoutAWindow_NothingIsCalled()
    {
        Drag(hasWindow: false).Start([@"C:\a.png"], Picture).Should().Be(FileDragResult.NotPossible);

        _calls.Should().BeEmpty();
        _asked.Should().Be(0, "the mouse is not Studio's to ask for either");
    }

    // Review round 1: Chromium drops such a drag at once, wherever the mouse is by then.
    [Fact]
    public void WhenTheButtonIsUpByThen_NothingIsCalled()
    {
        Drag(isButtonDown: false).Start([@"C:\a.png"], Picture).Should().Be(FileDragResult.NotPossible);

        _calls.Should().BeEmpty();
        _asked.Should().Be(1);
    }

    [Fact]
    public void WithoutAFile_NothingIsCalled()
    {
        Drag().Start([], Picture).Should().Be(FileDragResult.NotPossible);

        _calls.Should().BeEmpty();
    }

    // ---------- the log (#99) ----------

    [Fact]
    public void Log_ADrag_SaysHowManyFiles_OrWhyNot()
    {
        var log = new DiffusionNexus.Studio.Tests.Support.TestLog();
        ElectronFileDrag With(bool window = true, bool button = true, Action<string[], string>? call = null) =>
            new(() => window, () => button, call ?? ((_, _) => { }), log.For<ElectronFileDrag>());

        With().Start([@"C:\a.png", @"C:\b.png"], Picture);
        With(window: false).Start([@"C:\a.png"], Picture);
        With(button: false).Start([@"C:\a.png"], Picture);
        With().Start([.. Enumerable.Range(0, 5001).Select(i => $@"C:\{i}.png")], Picture);
        With(call: (_, _) => throw new InvalidOperationException("no bridge")).Start([@"C:\a.png"], Picture);

        log.Messages.Should().Equal(
            "2 files dragged out", "1 file not dragged out: Studio has no window", "1 file not dragged out: the mouse button was let go",
            "5,001 files not dragged out: too many files", "1 file could not be dragged out.");
        log.Log.Lines[0].Detail.Should().Be("C:\\a.png\nC:\\b.png");
        log.Log.Lines[4].Detail.Should().Contain("no bridge");
        log.NoMessageHolds("a.png");
    }

    [Fact]
    public void WhenTheBridgeIsGone_NothingWasStarted()
    {
        new ElectronFileDrag(() => true, () => true, (_, _) => throw new InvalidOperationException("no bridge")).Start([@"C:\a.png"], Picture).Should().Be(FileDragResult.NotPossible);
        new ElectronFileDrag(() => throw new InvalidOperationException("no bridge"), () => true, (_, _) => { }).Start([@"C:\a.png"], Picture).Should().Be(FileDragResult.NotPossible);
    }

    // The hook takes no more than 5,000, and a message of more than 1,000,000 bytes ends Electron.NET's connection.
    [Theory]
    [InlineData(5000, 40, true)]
    [InlineData(5001, 40, false)]
    [InlineData(4000, 200, true)]
    [InlineData(4600, 200, false)]
    public void MoreThanTheWayTakes_IsNotSent(int count, int length, bool isSent)
    {
        var file = @"C:\" + new string('x', length - 3);

        Drag().Start([.. Enumerable.Repeat(file, count)], Picture).Should().Be(isSent ? FileDragResult.Started : FileDragResult.TooMany);

        _calls.Should().HaveCount(isSent ? 1 : 0);
    }

    // Nobody can drag anything there, few files or many: the page says nothing.
    [Fact]
    public void WithoutAWindow_TooManyIsNoAnswer() =>
        Drag(hasWindow: false).Start([.. Enumerable.Repeat(@"C:\a.png", 5001)], Picture).Should().Be(FileDragResult.NotPossible);

    // Each of these letters may take six bytes on the way.
    [Fact]
    public void TheLengthThatCounts_IsTheOneOnTheWay() =>
        Drag().Start([.. Enumerable.Repeat(@"C:\" + new string('ä', 200), 1000)], Picture).Should().Be(FileDragResult.TooMany);

    [Fact]
    public void OutsideElectron_NothingIsDragged() => new NullFileDrag().Start([@"C:\a.png"], Picture).Should().Be(FileDragResult.NotPossible);
}
