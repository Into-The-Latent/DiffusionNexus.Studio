using DiffusionNexus.Studio.Core.Logging;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>What Studio's own helpers write and what anything else writes, as lines of the log (#99).</summary>
public class StudioLogProviderTests
{
    private const string Own = "DiffusionNexus.Studio.Core.Datasets.DatasetImport";

    private readonly StudioLog _log = new();
    private readonly LogSecrets _secrets = new();
    private readonly StepClock _clock = new();

    private ILogger Logger(string category = Own) => new StudioLogProvider(_log, _secrets, _clock).CreateLogger(category);

    private LogLine Line => _log.Lines.Should().ContainSingle().Subject;

    [Fact]
    public void AnOwnLine_KeepsTheMessageAndTheDetailApart()
    {
        Logger().Info("3 pictures could not be read", @"X:\a.png");

        Line.Should().Be(new LogLine(1, _clock.GetUtcNow(), LineLevel.Info, "DatasetImport", "3 pictures could not be read", @"X:\a.png"));
    }

    [Fact]
    public void AnOwnError_HasTheExceptionInItsDetailOnly()
    {
        Logger().Error("The file could not be read.", Thrown(@"Access to X:\secret name.png is denied"), @"X:\folder");

        (Line.Level, Line.Message).Should().Be((LineLevel.Error, "The file could not be read."));
        Line.Detail.Should().StartWith("X:\\folder\nSystem.IO.IOException: Access to X:\\secret name.png is denied").And.Contain("   at ");
    }

    [Fact]
    public void AForeignLine_IsAllDetail()
    {
        Logger("Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost")
            .LogError(Thrown("inner words"), "Unhandled exception for {File}", @"X:\secret name.png");

        (Line.Level, Line.Source, Line.Message).Should().Be((LineLevel.Error, "CircuitHost", "ASP.NET Core reported an error."));
        Line.Detail.Should().StartWith("Unhandled exception for X:\\secret name.png\nSystem.IO.IOException: inner words");
    }

    // The way a line was written counts, not who wrote it: a name may stand in any text that did not come through the helpers.
    [Fact]
    public void AnOwnClassThatGoesAroundTheHelpers_IsAllDetailToo()
    {
        Logger().LogWarning("Could not read {File}", @"X:\secret name.png");

        (Line.Message, Line.Detail).Should().Be(("Studio reported a warning.", @"Could not read X:\secret name.png"));
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning, "The database reported a warning.")]
    [InlineData("Microsoft.Hosting.Lifetime", LogLevel.Information, ".NET reported something.")]
    [InlineData("System.Net.Http.HttpClient", LogLevel.Critical, ".NET reported an error.")]
    [InlineData("ElectronNET.API.Bridge", LogLevel.Error, "Electron.NET reported an error.")]
    [InlineData("SomebodysLibrary.Thing", LogLevel.Error, "A library reported an error.")]
    public void AForeignMessage_IsItsSourceAndLevelInFixedWords(string category, LogLevel level, string message)
    {
        Logger(category).Log(level, "a name");

        (Line.Message, Line.Detail).Should().Be((message, "a name"));
    }

    [Theory]
    [InlineData(Own, LogLevel.Trace, false)]
    [InlineData(Own, LogLevel.Debug, true)]
    [InlineData("DiffusionNexusOther.Thing", LogLevel.Information, false)]
    [InlineData("Microsoft.AspNetCore.Routing", LogLevel.Information, false)]
    [InlineData("Microsoft.AspNetCore.Routing", LogLevel.Warning, true)]
    [InlineData("Microsoft.Hosting.Lifetime", LogLevel.Debug, false)]
    [InlineData("Microsoft.Hosting.Lifetime", LogLevel.Information, true)]
    [InlineData("Anything", LogLevel.Information, false)]
    [InlineData("Anything", LogLevel.Warning, true)]
    [InlineData("Anything", LogLevel.None, false)]
    public void Takes_StudiosOwnFromDebugOn_AndOfOthersWarnings(string category, LogLevel level, bool taken)
    {
        Logger(category).IsEnabled(level).Should().Be(taken);
        Logger(category).Log(level, "x");
        _log.Lines.Should().HaveCount(taken ? 1 : 0);
    }

    [Fact]
    public void AKey_IsInNoPartOfALine()
    {
        _secrets.Register("my-plain-key");

        Logger().Error("Asked with my-plain-key", Thrown("GET https://x.test/a?size=1&token=other-key&v=2 failed for my-plain-key"), "Authorization: Bearer third-key");
        Logger("Library.Thing").LogError(Thrown("my-plain-key"), "sent {Key}", "my-plain-key");

        _log.Lines.Should().HaveCount(2);
        foreach (var line in _log.Lines)
            (line.Message + line.Detail).Should().NotContainAny("my-plain-key", "other-key", "third-key").And.Contain("***");
        _log.Lines[0].Detail.Should().Contain("https://x.test/a?size=1&token=***&v=2 failed for ***");
    }

    [Fact]
    public void AVeryLongDetail_IsCut_AfterItsKeysAreGone()
    {
        _secrets.Register("my-plain-key");

        Logger().Info("x", new string('a', StudioLogProvider.LongestDetail - 5) + "my-plain-key and more");

        Line.Detail.Should().EndWith("a*** a\n… (cut)");
    }

    [Fact]
    public void AMessage_IsAlwaysOneLine()
    {
        Logger().Info("one\r\ntwo\nthree");

        Line.Message.Should().Be("one two three");
    }

    [Theory]
    [InlineData("DiffusionNexus.Studio.Electron.Services.Gallery.GalleryList", "GalleryList")]
    [InlineData("Some.Outer+Inner", "Inner")]
    [InlineData("Some.Generic`1[[Other.Type, Assembly]]", "Generic")]
    [InlineData("Some.Generic<Other.Type>", "Generic")]
    [InlineData("Plain", "Plain")]
    public void TheSource_IsTheClasssShortName(string category, string source) => StudioLogProvider.ShortName(category).Should().Be(source);

    [Fact]
    public void Logging_NeverThrowsIntoTheFeature()
    {
        var logger = Logger();

        logger.Invoking(l => l.Log(LogLevel.Error, default, "x", null, (_, _) => throw new InvalidOperationException())).Should().NotThrow();
        logger.Invoking(l => l.Error("x", new Unprintable())).Should().NotThrow();
        _log.Lines.Select(l => (l.Message, l.Detail)).Should().Equal(
            [("A log line could not be written.", null), ("x", typeof(Unprintable).FullName)], "that something failed is still said");
    }

    // Whoever writes a line wrong does so again and again.
    [Fact]
    public void ALineThatCannotBeWritten_LeavesATrace_OnceAMinute()
    {
        var logger = Logger("Library.Thing");
        void Fail() => logger.Log(LogLevel.Error, default, "secret name", null, (_, _) => throw new InvalidOperationException("secret name"));

        for (var i = 0; i < 5; i++) Fail();
        Line.Should().Be(new LogLine(1, _clock.GetUtcNow(), LineLevel.Warning, "Thing", "A log line could not be written."));

        _clock.Now += TimeSpan.FromSeconds(59);
        Fail();
        _log.Lines.Should().HaveCount(1);
        _clock.Now += TimeSpan.FromSeconds(1);
        Fail();
        _log.Lines.Should().HaveCount(2);
    }

    // A server's whole answer in an exception: a line says that something is missing, also when little is left of it.
    [Fact]
    public void AHugeDetail_IsSaidToBeCut()
    {
        Logger().Info("x", "api_key=" + new string('a', 2_000_000));

        Line.Detail.Should().EndWith("… (cut)").And.NotContain("aaa");
    }

    [Fact]
    public void AHugeMessage_IsSaidToBeCut()
    {
        Logger().Info(new string('a', LogSecrets.LongestText + 1), "x");
        Logger().Info(new string('a', LogSecrets.LongestText), "x");

        _log.Lines[0].Message.Should().EndWith("a … (cut)");
        _log.Lines[1].Message.Should().EndWith("aa");
    }

    // Windows' event log and the console listen too: Studio's names are not theirs.
    [Fact]
    public void AnotherListener_IsGivenTheMessageAlone()
    {
        var other = new Collector();

        other.Error("It failed.", new IOException(@"X:\secret name.png"), @"X:\folder");

        other.Texts.Should().Equal("It failed.");
        other.Exceptions.Should().Equal([null]);
    }

    // ---------- steps ----------

    [Fact]
    public void AStep_SaysItsStartItsEndAndTheTime()
    {
        var step = Logger().Step("Reading the folders", @"X:\a", _clock);
        _clock.Now += TimeSpan.FromSeconds(2.1);
        step.Done("5,300 files", "more");

        _log.Lines.Select(l => (l.Level, l.Message, l.Detail)).Should().Equal(
            (LineLevel.Debug, "Reading the folders: started", @"X:\a"),
            (LineLevel.Info, "Reading the folders: done in 2.1 s (5,300 files)", "more"));
    }

    // Whoever measures it cannot know whether it did what it was for.
    [Fact]
    public void AStepThatFinished_ClaimsNoSuccess()
    {
        Logger().Step("Tidying", clock: _clock).Finished();

        (_log.Lines[1].Level, _log.Lines[1].Message).Should().Be((LineLevel.Info, "Tidying: finished in 0.0 s"));
    }

    [Fact]
    public void AStepThatFails_HasTheExceptionAsDetail()
    {
        var step = Logger().Step("Reading", clock: _clock);
        _clock.Now += TimeSpan.FromSeconds(200);
        step.Failed(new IOException(@"X:\secret name.png"));

        (_log.Lines[1].Level, _log.Lines[1].Message).Should().Be((LineLevel.Error, "Reading: failed after 3 min 20 s"));
        _log.Lines[1].Detail.Should().Contain(@"X:\secret name.png");
    }

    [Fact]
    public void AStepThatIsStopped_SaysSo_AndOnlyItsFirstEndCounts()
    {
        var step = Logger().Step("Reading", clock: _clock);
        step.Stopped();
        step.Failed(new IOException());
        step.Done();

        _log.Lines.Skip(1).Select(l => (l.Level, l.Message)).Should().Equal((LineLevel.Info, "Reading: stopped after 0.0 s"));
    }

    [Fact]
    public void AStepThatIsStoppedAgainAndAgain_CanSaySoAtDebug()
    {
        Logger().Step("Reading", clock: _clock).Stopped("3 files", level: LogLevel.Debug);

        (_log.Lines[^1].Level, _log.Lines[^1].Message).Should().Be((LineLevel.Debug, "Reading: stopped after 0.0 s (3 files)"));
    }

    private static IOException Thrown(string message)
    {
        try
        {
            throw new IOException(message);
        }
        catch (IOException ex)
        {
            return ex;
        }
    }

    private sealed class Unprintable : Exception
    {
        public override string ToString() => throw new InvalidOperationException();
    }

    private sealed class Collector : ILogger
    {
        public List<string> Texts { get; } = [];

        public List<Exception?> Exceptions { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Texts.Add(formatter(state, exception));
            Texts.Should().AllBe(state!.ToString());
            Exceptions.Add(exception);
        }
    }
}
