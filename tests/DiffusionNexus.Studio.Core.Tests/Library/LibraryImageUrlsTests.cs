using System.Globalization;
using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>
/// The one builder of picture URLs: the version token makes a URL name one picture for good, so the browser may cache
/// a thumbnail for a year without showing another picture after the library was started over.
/// </summary>
public class LibraryImageUrlsTests
{
    [Fact]
    public void Thumb_And_Full_CarryTheVersion_InvariantCulture()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
        try
        {
            LibraryImageUrls.Thumb(1234567, "0f8e2a").Should().Be("library/images/1234567?size=thumb&v=0f8e2a");
            LibraryImageUrls.Full(1234567, "0f8e2a").Should().Be("library/images/1234567?size=full&v=0f8e2a");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    [Fact]
    public void WithoutVersion_NoVersionParameter()
    {
        LibraryImageUrls.Thumb(42, null).Should().Be("library/images/42?size=thumb");
        LibraryImageUrls.Full(42, null).Should().Be("library/images/42?size=full");
    }

    [Fact]
    public void Version_IsUrlEncoded()
    {
        LibraryImageUrls.Thumb(7, "a b&c=d/é").Should().Be("library/images/7?size=thumb&v=a%20b%26c%3Dd%2F%C3%A9");
    }
}
