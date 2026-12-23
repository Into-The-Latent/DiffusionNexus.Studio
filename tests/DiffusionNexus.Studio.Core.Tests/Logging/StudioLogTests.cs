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
        _log.Warnings.Should().Be(5003);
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
