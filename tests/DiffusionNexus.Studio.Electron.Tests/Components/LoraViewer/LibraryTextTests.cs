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
}
