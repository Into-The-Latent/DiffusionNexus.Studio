using System.Text;
using DiffusionNexus.Studio.Core.Logging;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

public class LogTextTests
{
    private static readonly LogLine Line = new(1, new DateTimeOffset(2026, 12, 23, 13, 2, 11, 5, TimeSpan.Zero), LineLevel.Warning, "Source", "Message", "one\r\n\r\n2026-12-23 14:02:11.123 ERR [Fake] two\n");

    private static string Text(bool withDetail = true) =>
        new StringBuilder().AppendLogLine(Line, new StepClock().Zone, withDetail).ToString().ReplaceLineEndings("\n");

    // A detail holds foreign text: it can never pass for a line of its own.
    [Fact]
    public void ADetail_IsIndentedLineByLine() =>
        Text().Should().Be("2026-12-23 14:02:11.005 WRN [Source] Message\n    one\n    \n    2026-12-23 14:02:11.123 ERR [Fake] two\n");

    [Fact]
    public void WithoutDetails_TheMessageAlone() => Text(withDetail: false).Should().Be("2026-12-23 14:02:11.005 WRN [Source] Message\n");

    [Fact]
    public void AListOfNames_EndsWithHowManyMoreThereAre()
    {
        LogText.List([]).Should().BeNull();
        LogText.List(["a", "b"]).Should().Be("a\nb");
        LogText.List(Enumerable.Range(1, 1503).Select(i => $"{i}"), most: 3).Should().Be("1\n2\n3\n… and 1,500 more");
    }

    [Theory]
    [InlineData(0, "0 files")]
    [InlineData(1, "1 file")]
    [InlineData(5300, "5,300 files")]
    public void Count_IsTheSameOnEveryPc(int count, string text) => LogText.Count(count, "file", "files").Should().Be(text);
}
