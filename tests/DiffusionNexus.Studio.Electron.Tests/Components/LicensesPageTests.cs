using Bunit;
using DiffusionNexus.Studio.Electron.Components.Pages;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>
/// The third-party notices ship inside the app so the Licences page works offline. The text is the
/// generated THIRD-PARTY-NOTICES.txt at the repo root, embedded at build time.
/// </summary>
public class LicensesPageTests : BunitContext
{
    [Fact]
    public void The_embedded_notices_are_the_generated_file()
    {
        var text = ThirdPartyNotices.Load();

        text.Should().StartWith("=".PadRight(80, '='));
        text.Should().Contain("THIRD-PARTY SOFTWARE NOTICES AND INFORMATION");
        text.Should().Contain("DiffusionNexus Studio by Into the Latent");
        text.Should().Contain("5. NODE.JS PACKAGES BUNDLED INTO THE APPLICATION");
        text.Should().EndWith("END OF THIRD-PARTY NOTICES");
    }

    [Fact]
    public void The_notices_name_the_setup_programs_components()
    {
        var text = ThirdPartyNotices.Load();

        text.Should().Contain("### NSIS - Zlib");
        text.Should().Contain("### 7-Zip nsis7z plugin - LGPL-2.1-only");
    }

    [Fact]
    public void The_notices_are_read_once_not_on_every_render()
    {
        ReferenceEquals(ThirdPartyNotices.Load(), ThirdPartyNotices.Load()).Should().BeTrue();
    }

    [Fact]
    public void The_page_shows_the_notices()
    {
        var cut = Render<Licenses>();

        cut.Find("h1").TextContent.Should().Be("Third-party licences");
        cut.Find("pre.notices").TextContent.Should().Contain("THIRD-PARTY SOFTWARE NOTICES AND INFORMATION");
    }
}
