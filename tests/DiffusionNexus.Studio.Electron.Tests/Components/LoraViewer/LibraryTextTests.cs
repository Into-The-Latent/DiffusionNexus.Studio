using System.Globalization;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.LoraViewer;

/// <summary>The library pages' number formats: invariant, whatever the PC's locale.</summary>
public class LibraryTextTests
{
    [Theory]
    [InlineData(null, "–")]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1,023 B")]
    [InlineData(1024L, "1 KB")]
    [InlineData(831_488L, "812 KB")]
    [InlineData(228_480_000L, "217.9 MB")]
    [InlineData(1_288_490_189L, "1.2 GB")]
    [InlineData(1_099_511_627_776L, "1.0 TB")]
    public void Size_IsBinaryWithOneDecimalFromMegabytes(long? bytes, string expected)
    {
        LibraryText.Size(bytes).Should().Be(expected);
    }

    // Final review E13: the unit is picked after rounding, never "1,024 KB" or "1024.0 MB".
    [Theory]
    [InlineData(1_048_063L, "1,023 KB")]              // 1,023.499 KB
    [InlineData(1_048_064L, "1.0 MB")]                // 1,023.5 KB rounds to 1,024 KB
    [InlineData(1_048_100L, "1.0 MB")]
    [InlineData(1_048_575L, "1.0 MB")]
    [InlineData(1_048_576L, "1.0 MB")]
    [InlineData(1_073_689_395L, "1023.9 MB")]         // 1,023.9499998 MB
    [InlineData(1_073_689_396L, "1.0 GB")]            // 1,023.95 MB rounds to 1,024.0 MB
    [InlineData(1_099_457_940_684L, "1023.9 GB")]         // 1,023.9499999 GB
    [InlineData(1_099_457_940_685L, "1.0 TB")]            // 1,023.95 GB rounds to 1,024.0 GB
    public void Size_PicksTheUnitAfterRounding(long bytes, string expected)
    {
        LibraryText.Size(bytes).Should().Be(expected);
    }

    [Fact]
    public void Size_IsInvariant_UnderAGermanLocale()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
        try
        {
            LibraryText.Size(228_480_000).Should().Be("217.9 MB");
            LibraryText.Size(1_288_490_189).Should().Be("1.2 GB");
            LibraryText.Size(1023).Should().Be("1,023 B");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    // A fixed zone two hours east of UTC, so the result does not depend on the machine's own zone (review round 1 of
    // task 12: a test that re-derives the value with ToLocalTime() proves nothing on a UTC machine).
    private static readonly TimeZoneInfo PlusTwo =
        TimeZoneInfo.CreateCustomTimeZone("Test+02", TimeSpan.FromHours(2), "Test+02", "Test+02");

    [Theory]
    [InlineData("2026-12-01T10:05:00+00:00", "2026-12-01 12:05")]
    [InlineData("2026-12-01T23:30:00+00:00", "2026-12-02 01:30")]
    [InlineData("2026-12-01T10:05:00-05:00", "2026-12-01 17:05")]
    public void Moment_IsInTheGivenZone_YearFirst(string at, string expected)
    {
        LibraryText.Moment(DateTimeOffset.Parse(at, CultureInfo.InvariantCulture), PlusTwo).Should().Be(expected);
    }

    [Fact]
    public void Moment_IsInvariant_UnderAGermanLocale()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
        try
        {
            LibraryText.Moment(new DateTimeOffset(2026, 3, 4, 5, 6, 0, TimeSpan.Zero), PlusTwo).Should().Be("2026-03-04 07:06");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    [Fact]
    public void Moment_WithoutAZone_UsesTheLocalOne()
    {
        var at = new DateTimeOffset(2026, 12, 1, 10, 5, 0, TimeSpan.Zero);

        LibraryText.Moment(at).Should().Be(LibraryText.Moment(at, TimeZoneInfo.Local));
    }
}
