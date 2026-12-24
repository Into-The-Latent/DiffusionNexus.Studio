using DiffusionNexus.Studio.Core.Logging;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

public class StudioLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 2, 11, TimeSpan.FromHours(1));

    private readonly StudioLog _log = new();

    [Fact]
    public void Add_KeepsTheLinesInTheirOrder_WithTheTimeInUtc()
    {
        _log.Add(Now, LineLevel.Info, "A", "one");
        _log.Add(Now, LineLevel.Error, "B", "two", "why");

        _log.Lines.Should().Equal(
            new LogLine(1, Now.ToUniversalTime(), LineLevel.Info, "A", "one"),
            new LogLine(2, Now.ToUniversalTime(), LineLevel.Error, "B", "two", "why"));
        _log.Lines[0].Time.Offset.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void ABlankDetail_IsNone()
    {
        _log.Add(Now, LineLevel.Info, "A", "one", " \n");

        _log.Lines[0].Detail.Should().BeNull();
    }

    [Fact]
    public void Add_DropsTheOldest_AndGoesOnCounting()
    {
        for (var i = 0; i < StudioLog.Most + 3; i++)
            _log.Add(Now, LineLevel.Warning, "A", "x");

        _log.Lines.Should().HaveCount(5000);
        _log.Lines[0].Number.Should().Be(4);
    }

    // The reviewer's probe: the error was gone, and the footer still said "1 error".
    [Fact]
    public void DebugLines_PushNothingElseOut()
    {
        _log.Add(Now, LineLevel.Error, "A", "the error");
        for (var i = 0; i < 6000; i++) _log.Add(Now, LineLevel.Debug, "A", "x");

        _log.Lines.Should().HaveCount(2001);
        _log.Lines[0].Message.Should().Be("the error");
        _log.Lines[1].Number.Should().Be(4002);
        _log.Errors.Should().Be(1);
    }

    [Fact]
    public void TheDebugLines_StandAmongTheOthersInTheOrderTheyWereWritten()
    {
        foreach (var level in new[] { LineLevel.Debug, LineLevel.Info, LineLevel.Debug, LineLevel.Debug, LineLevel.Error, LineLevel.Info, LineLevel.Debug })
            _log.Add(Now, level, "A", "x");
        List<long> written = [];

        _log.WriteTo(l => written.Add(l.Number));

        _log.Lines.Select(l => l.Number).Should().Equal(1, 2, 3, 4, 5, 6, 7);
        _log.Lines.Select(l => l.Level).Should().Equal(LineLevel.Debug, LineLevel.Info, LineLevel.Debug, LineLevel.Debug, LineLevel.Error, LineLevel.Info, LineLevel.Debug);
        written.Should().Equal(1, 2, 3, 4, 5, 6, 7);
    }

    // 5,000 lines with 16,000 characters each would be 160 MB.
    [Fact]
    public void TheText_IsBounded_DebugLinesGoFirst_ThenTheOldest_AndTheCountsFollow()
    {
        var log = new StudioLog(mostText: 10_000);
        log.Add(Now, LineLevel.Error, "A", "error", new string('x', 1995));
        log.Add(Now, LineLevel.Debug, "A", "debug", new string('x', 1995));
        log.Add(Now, LineLevel.Warning, "A", "warng", new string('x', 1995));
        log.Add(Now, LineLevel.Debug, "A", "debug", new string('x', 1995));
        log.Add(Now, LineLevel.Info, "A", "infor", new string('x', 1995));
        log.Lines.Should().HaveCount(5, "that is just what fits");

        log.Add(Now, LineLevel.Info, "A", "x");
        log.Lines.Select(l => l.Number).Should().Equal(1, 3, 4, 5, 6);
        (log.Warnings, log.Errors).Should().Be((1, 1));

        // Also when it is the newest: no number of them, and no length, pushes an error out.
        log.Add(Now, LineLevel.Debug, "A", "y", new string('x', 9000));
        log.Lines.Select(l => l.Number).Should().Equal(1, 3, 5, 6);
        (log.Warnings, log.Errors).Should().Be((1, 1));

        log.Add(Now, LineLevel.Info, "A", "y", new string('x', 4999));
        log.Lines.Select(l => l.Number).Should().Equal(3, 5, 6, 8);
        (log.Warnings, log.Errors).Should().Be((1, 0));

        log.Add(Now, LineLevel.Info, "A", "z", new string('x', 20_000));
        log.Lines.Select(l => l.Number).Should().Equal([9], "the newest is always there");

        log.Clear();
        for (var i = 0; i < 5; i++) log.Add(Now, LineLevel.Info, "A", "again", new string('x', 1995));
        log.Lines.Should().HaveCount(5, "the text is counted anew");
        StudioLog.MostText.Should().Be(16 * 1024 * 1024);
    }

    // The footer's number opens the drawer: what it counts has to be there.
    [Fact]
    public void TheCounts_AreAlwaysThoseOfTheLinesThatCanBeShown()
    {
        var level = new Random(99);
        for (var i = 0; i < 12_000; i++)
        {
            _log.Add(Now, (LineLevel)level.Next(4), "A", "x");
            if (i % 500 == 0) Agree();
        }

        for (var i = 0; i < StudioLog.Most; i++) _log.Add(Now, LineLevel.Info, "A", "x");
        Agree();
        (_log.Warnings, _log.Errors).Should().Be((0, 0));

        void Agree() => (_log.Warnings, _log.Errors).Should().Be((_log.Lines.Count(l => l.Level == LineLevel.Warning), _log.Lines.Count(l => l.Level == LineLevel.Error)));
    }

    [Fact]
    public void WarningsAndErrors_AreCountedUntilTheClear()
    {
        _log.Add(Now, LineLevel.Debug, "A", "x");
        _log.Add(Now, LineLevel.Warning, "A", "x");
        _log.Add(Now, LineLevel.Error, "A", "x");
        _log.Add(Now, LineLevel.Error, "A", "x");
        (_log.Warnings, _log.Errors).Should().Be((1, 2));

        _log.Clear();

        (_log.Warnings, _log.Errors, _log.Lines.Count).Should().Be((0, 0, 0));
        _log.Add(Now, LineLevel.Error, "A", "x");
        _log.Errors.Should().Be(1);
        _log.Lines[0].Number.Should().Be(5, "a line is never taken for one that was cleared");
    }

    [Fact]
    public void Changed_IsRaisedForEachLineAndTheClear_AndAListenerThatThrowsHurtsNobody()
    {
        var raised = 0;
        _log.Changed += () => throw new InvalidOperationException();
        _log.Changed += () => raised++;

        _log.Add(Now, LineLevel.Info, "A", "x");
        _log.Clear();

        raised.Should().Be(2);
    }

    [Fact]
    public async Task Add_FromManyThreads_LosesNothing()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 500; i++)
                _log.Add(Now, LineLevel.Warning, "A", "x");
        })));

        _log.Warnings.Should().Be(4000);
        _log.Lines.Select(l => l.Number).Should().Equal(Enumerable.Range(1, 4000).Select(i => (long)i));
    }

    [Fact]
    public void WriteTo_GivesWhatIsThereAndThenEachNewLine()
    {
        var written = new List<string>();
        _log.Add(Now, LineLevel.Info, "A", "before");

        _log.WriteTo(l => written.Add(l.Message));
        _log.Add(Now, LineLevel.Info, "A", "after");
        _log.Clear();

        written.Should().Equal("before", "after");
    }
}
