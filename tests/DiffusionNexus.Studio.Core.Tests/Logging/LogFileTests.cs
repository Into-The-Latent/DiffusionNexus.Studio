using System.Diagnostics;
using System.Text;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>The log's files (#99), only ever in a folder of the test's own.</summary>
public sealed class LogFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-log-{Guid.NewGuid():N}");
    private readonly StudioLog _log = new();
    private readonly LogSecrets _secrets = new();
    private readonly StepClock _clock = new();

    // Ends a test that would hang. No test counts on it: how busy the PC is must not matter.
    private static readonly TimeSpan Guard = TimeSpan.FromMinutes(2);

    // Nothing is written by itself in these tests unless one says so (Alone): they call Flush, or take the background's turns.
    private LogFileOptions _options = new() { InBackground = false, LongestFlush = Guard };

    /// <summary>The background runs, as in the app.</summary>
    private LogFileOptions Alone(TimeSpan interval) => _options with { InBackground = true, Interval = interval };

    private string Folder => Path.Combine(_root, "logs");

    private readonly List<LogFile> _opened = [];

    public void Dispose()
    {
        // Or its background would make the folder again.
        foreach (var file in _opened)
        {
            file.Dispose();
            file.Background?.Wait(Guard);
        }

        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private LogFile New(StudioLog? log = null)
    {
        var file = new LogFile(log ?? _log, _secrets, Folder, _clock, _options);
        _opened.Add(file);
        return file;
    }

    private LogFile Started()
    {
        var file = New();
        file.Start("1.2.3");
        return file;
    }

    private void Add(string message, string? detail = null, LineLevel level = LineLevel.Info) => _log.Add(_clock.Now, level, "Source", message, detail);

    private string Read(string name) => ReadShared(Path.Combine(Folder, name));

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(stream, Encoding.UTF8).ReadToEnd();
    }

    private IEnumerable<string> Files => Directory.GetFiles(Folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal);

    private void Place(string name, int bytes = 3)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, name), new byte[bytes]);
    }

    // The background makes the folder a moment before the file.
    private bool IsWritten(string text) => File.Exists(Path.Combine(Folder, "studio-2026-12-23.log")) && Read("studio-2026-12-23.log").Contains(text);

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var clock = Stopwatch.StartNew(); !condition() && clock.Elapsed < Guard;)
            await Task.Delay(10);
        condition().Should().BeTrue(what);
    }

    [Fact]
    public void BeforeTheStart_NothingIsWrittenAndNoFolderIsMade()
    {
        _options = new LogFileOptions();
        var file = New();
        Add("one", level: LineLevel.Error);
        file.Flush();
        file.Turn();

        file.Background.Should().BeNull();
        Directory.Exists(_root).Should().BeFalse();
    }

    [Fact]
    public void AfterTheStart_TheFileHasTheHeaderWhatWasThereAndEachNewLine()
    {
        Add("before");
        var file = Started();
        Add("a message", "X:\\a.png\r\nX:\\b.png\n");
        file.Flush();

        Files.Should().Equal("studio-2026-12-23.log");
        Read("studio-2026-12-23.log").ReplaceLineEndings("\n").Should().Be(
            $"===== DiffusionNexus Studio 1.2.3 started 2026-12-23 14:02:11 +01:00 on {Environment.OSVersion.VersionString} =====\n"
            + "2026-12-23 14:02:11.123 INF [Source] before\n"
            + "2026-12-23 14:02:11.123 INF [Source] a message\n"
            + "    X:\\a.png\n"
            + "    X:\\b.png\n");
    }

    [Fact]
    public void TheHeader_NamesNeitherTheUserNorThePc()
    {
        var header = LogFile.Header("1.2.3", _clock.Now);

        header.Should().NotContainAny(Environment.UserName, Environment.MachineName, @":\");
    }

    [Fact]
    public void ASecondStart_AddsToTheDaysFile_AndASecondCallOfStartDoesNothing()
    {
        var first = Started();
        first.Start("1.2.3");
        first.Flush();
        var second = New(new StudioLog());
        second.Start("1.2.4");
        second.Flush();

        Read("studio-2026-12-23.log").Split("=====", StringSplitOptions.RemoveEmptyEntries).Count(p => p.Contains(" started ")).Should().Be(2);
    }

    // The local day counts: 23:30 UTC is the next day already where the clock is one hour ahead.
    [Fact]
    public void ANewLocalDay_HasAFileOfItsOwn()
    {
        var file = Started();
        _clock.Now = new DateTimeOffset(2026, 12, 23, 23, 30, 0, TimeSpan.Zero);
        Add("after midnight");
        file.Flush();

        Files.Should().Equal("studio-2026-12-23.log", "studio-2026-12-24.log");
        Read("studio-2026-12-24.log").Should().StartWith("2026-12-24 00:30:00.000 INF [Source] after midnight");
    }

    [Fact]
    public void AFullFile_GoesOnInAnotherOne()
    {
        _options = _options with { LargestFile = 1000 };
        var file = Started();
        for (var i = 0; i < 60; i++) Add($"line {i:00}");
        file.Flush();

        Files.Should().Equal("studio-2026-12-23.log", "studio-2026-12-23_2.log", "studio-2026-12-23_3.log");
        var all = string.Concat(Files.Select(Read));
        Enumerable.Range(0, 60).Should().OnlyContain(i => all.Contains($"line {i:00}"));
        new FileInfo(Path.Combine(Folder, "studio-2026-12-23.log")).Length.Should().BeInRange(1000, 1100);
    }

    [Fact]
    public void AStart_GoesOnInTheDaysLastFile()
    {
        _options = _options with { LargestFile = 1000 };
        Place("studio-2026-12-23.log", 1000);
        Place("studio-2026-12-23_2.log", 1000);
        Place("studio-2026-12-23_10.log", 10);

        Started().Flush();

        Files.Should().NotContain("studio-2026-12-23_3.log");
        Read("studio-2026-12-23_10.log").Should().Contain("DiffusionNexus Studio 1.2.3");
    }

    [Fact]
    public async Task AtTheStart_FilesOlderThanAWeekGo_AndNoOtherFile()
    {
        _options = Alone(TimeSpan.FromHours(1));
        foreach (var name in new[] { "studio-2026-12-15.log", "studio-2026-12-15_2.log", "studio-2026-12-16.log", "studio-2026-12-22.log", "studio-2020-01-01.txt", "studio-other.log", "notes.log" })
            Place(name);

        Started().Flush();

        await Until(() => !File.Exists(Path.Combine(Folder, "studio-2026-12-15_2.log")), "the old files go in the background");
        Files.Should().Equal("notes.log", "studio-2020-01-01.txt", "studio-2026-12-16.log", "studio-2026-12-22.log", "studio-2026-12-23.log", "studio-other.log");
    }

    [Fact]
    public void AtTheStart_TheOldestGoUntilTheRestIsSmallEnough()
    {
        _options = _options with { LargestFolder = 250 };
        foreach (var name in new[] { "studio-2026-12-20.log", "studio-2026-12-21.log", "studio-2026-12-22.log", "studio-2026-12-22_2.log" })
            Place(name, 100);

        Started().CleanUp();

        Files.Should().Equal("studio-2026-12-22.log", "studio-2026-12-22_2.log");
    }

    [Fact]
    public async Task ALine_IsWrittenByItself_WithinTheInterval()
    {
        _options = Alone(TimeSpan.FromMilliseconds(50));
        Started();
        Add("by itself");

        await Until(() => IsWritten("by itself"), "the background writes it");
    }

    // The process is ended at once when the window closes, and an error is what is looked for afterwards.
    [Fact]
    public async Task AnError_WaitsForNothing()
    {
        _options = Alone(TimeSpan.FromHours(1));
        Started().FlushSoon();
        await Until(() => IsWritten("DiffusionNexus Studio 1.2.3"), "the background waits for the next line from here on");

        Add("it broke", level: LineLevel.Error);

        await Until(() => IsWritten("it broke"), "an hour is the interval here");
    }

    [Fact]
    public void AFolderThatCannotBeWritten_IsSaidOnce_AndTheConsoleGoesOn()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Folder, "a file has the folder's name");
        var file = Started();
        Add("one");

        file.Turn().Should().BeFalse();
        file.Turn().Should().BeFalse();
        _log.Warnings.Should().Be(0, "another program may hold it for a moment");
        for (var i = 0; i < 5; i++) file.Turn();
        Add("two");
        file.Turn();

        _log.Lines.Should().ContainSingle(l => l.Message == "The log file cannot be written.")
            .Which.Should().Match<LogLine>(l => l.Level == LineLevel.Warning && l.Detail != null);
        _log.Lines.Select(l => l.Message).Should().Contain(["one", "two"]);
    }

    // A virus scanner, or an editor, may hold the file for a while.
    [Fact]
    public void WhatCouldNotBeWritten_ComesLater_OnceAndInItsOrder()
    {
        Place("studio-2026-12-23.log", 0);
        LogFile file;
        using (new FileStream(Path.Combine(Folder, "studio-2026-12-23.log"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            file = Started();
            Add("one");
            for (var i = 0; i < 3; i++) file.Turn().Should().BeFalse("it is refused");
            Add("two");
        }

        file.Turn().Should().BeTrue("the file is free again");
        file.Turn().Should().BeTrue();
        var lines = Read("studio-2026-12-23.log").Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !l.StartsWith(' ')).Select(l => l.TrimEnd().Split(' ')[^1]);
        lines.Should().Equal("=====", "one", "written.", "two");
    }

    [Fact]
    public void WhatComesWhileAWriteFails_StandsBehindWhatWaited()
    {
        var isFirst = true;
        _options = _options with
        {
            Write = (file, bytes) =>
            {
                if (isFirst)
                {
                    isFirst = false;
                    Add("two");
                    throw new IOException("the drive went away");
                }

                file.Write(bytes);
            }
        };
        var file = Started();
        Add("one");

        file.Turn().Should().BeFalse();
        file.Turn().Should().BeTrue();

        Read("studio-2026-12-23.log").Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ')[^1]).Should().Equal("=====", "one", "two");
    }

    [Fact]
    public async Task TheBackground_TriesAgainByItself_AlsoWhenNothingNewComes()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Folder, "in the way");
        _options = Alone(TimeSpan.FromMilliseconds(5));
        Started();

        await Until(() => _log.Warnings == 1, "it was refused three times");
        File.Delete(Folder);

        await Until(() => IsWritten("DiffusionNexus Studio 1.2.3"), "the drive is back");
    }

    [Fact]
    public void TooMuchThatWaits_LosesTheOldest_AndTheFileSaysHowMany()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Folder, "in the way");
        _options = _options with { MostWaiting = 100 };
        var file = Started();
        for (var i = 0; i < 105; i++) Add($"line {i:000}");
        file.Flush();
        File.Delete(Folder);
        file.Flush();

        var text = Read("studio-2026-12-23.log");
        text.Should().MatchRegex(@"^===== \d lines are missing here =====").And.Contain("line 104").And.NotContain("line 000");
        text.Split('\n').Count(l => l.Contains("[Source] line ")).Should().BeInRange(90, 100);
    }

    // Long details, and a drive that is away for hours: the lines that wait may not eat the memory.
    [Fact]
    public void TheTextThatWaits_IsBounded_AndTheConsoleSaysOnceThatLinesAreMissing()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Folder, "in the way");
        _options = _options with { MostWaitingText = 100_000 };
        var file = Started();
        for (var i = 0; i < 100; i++)
        {
            Add($"line {i:000}", new string('x', 10_000));
            if (i % 20 == 19) file.Turn().Should().BeFalse();
        }

        _log.Lines.Should().ContainSingle(l => l.Message == "Lines are missing in the log file: more came than it could take." && l.Level == LineLevel.Warning);

        File.Delete(Folder);
        file.Turn().Should().BeTrue("the drive is back");
        var text = Read("studio-2026-12-23.log");
        text.Length.Should().BeInRange(80_000, 100_000);
        text.Should().MatchRegex(@"^===== \d+ lines are missing here =====").And.Contain("line 099").And.NotContain("line 080");
    }

    // A drive that fills up takes a part of a batch.
    [Fact]
    public void ABatchThatWasWrittenHalf_IsTakenBack_AndComesWhole()
    {
        var isFull = false;
        _options = _options with
        {
            Write = (file, bytes) =>
            {
                file.Write(bytes.AsSpan(0, isFull ? bytes.Length / 2 : bytes.Length));
                if (isFull) throw new IOException("There is not enough space on the disk.");
            }
        };
        var file = Started();
        Add("before");
        file.Flush();
        isFull = true;
        Add("a line that is torn", "its detail");
        file.Flush();
        Read("studio-2026-12-23.log").Should().EndWith("before" + Environment.NewLine, "no half of a line stays");

        isFull = false;
        Add("after");
        file.Flush();

        var lines = Read("studio-2026-12-23.log").Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Skip(1).Where(l => !l.Contains("[LogFile]") && !l.Contains("not enough space"));
        lines.Select(l => l.Split("] ")[^1]).Should().Equal("before", "a line that is torn", "    its detail", "after");
    }

    [Fact]
    public async Task FlushSoon_WaitsForNothing_AndTheBackgroundWritesAtOnce()
    {
        using var writing = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        var isDone = false;
        _options = Alone(TimeSpan.FromHours(1)) with
        {
            Write = (file, bytes) =>
            {
                writing.Set();
                goOn.Wait(TimeSpan.FromSeconds(30));
                Volatile.Write(ref isDone, true);
                file.Write(bytes);
            }
        };
        var file = Started();
        file.FlushSoon();
        writing.Wait(Guard).Should().BeTrue("an hour is the interval here");

        // The disk goes on after this only: whoever waits for it comes back when it is done.
        Add("while the disk is slow");
        file.FlushSoon();
        Volatile.Read(ref isDone).Should().BeFalse("the disk is still writing");

        goOn.Set();
        await Until(() => IsWritten("while the disk is slow"), "it is written then");
    }

    [Fact]
    public void WhyTheFileCannotBeWritten_GoesThroughTheRedactorToo()
    {
        _secrets.Register("made-up-key");
        _options = _options with { Write = (_, _) => throw new IOException("made-up-key was refused, api_key=abc") };
        var file = Started();

        for (var i = 0; i < 3; i++) file.Turn();

        _log.Lines.Single(l => l.Message == "The log file cannot be written.").Detail.Should().Be("*** was refused, api_key=***");
    }

    [Fact]
    public void TheEnd_WritesWhatWaits_AndNothingAfterIt()
    {
        var file = Started();
        Add("at the end");
        file.Dispose();
        Add("later", level: LineLevel.Error);
        file.Flush();

        Read("studio-2026-12-23.log").Should().Contain("at the end").And.NotContain("later");
    }

    [Fact]
    public void OthersCanReadTheFileWhileStudioRuns()
    {
        var file = Started();
        file.Flush();
        using var reader = new FileStream(Path.Combine(Folder, "studio-2026-12-23.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        Add("while it is read");
        file.Flush();

        new StreamReader(reader).ReadToEnd().Should().Contain("while it is read");
    }
}
