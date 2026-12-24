using System.Globalization;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

public class DurationTextTests
{
    [Theory]
    [InlineData(0, "0.0 s")]
    [InlineData(-3, "0.0 s")]
    [InlineData(0.04, "0.0 s")]
    [InlineData(2.14, "2.1 s")]
    [InlineData(9.94, "9.9 s")]
    [InlineData(9.96, "10 s")]
    [InlineData(42.4, "42 s")]
    [InlineData(59.6, "1 min 0 s")]
    [InlineData(200, "3 min 20 s")]
    [InlineData(3599.7, "1 h 0 min")]
    [InlineData(4500, "1 h 15 min")]
    public void Of_WritesIt(double seconds, string text) => DurationText.Of(TimeSpan.FromSeconds(seconds)).Should().Be(text);

    [Fact]
    public void Of_IgnoresThePcsLocale()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            DurationText.Of(TimeSpan.FromSeconds(2.1)).Should().Be("2.1 s");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
