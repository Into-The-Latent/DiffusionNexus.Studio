using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The start-up screen (#28): the page Electron.NET shows from the moment Electron is up until the main
/// window exists. Electron.NET copies only the one file the project names next to its host, so the page
/// has to carry everything it shows.
/// </summary>
public class StartUpScreenTests
{
    private static readonly string ProjectFolder = FindProjectFolder();

    [Fact]
    public void Project_names_a_start_up_page_that_exists()
    {
        var project = XDocument.Load(Path.Combine(ProjectFolder, "DiffusionNexus.Studio.Electron.csproj"));

        var named = project.Descendants("ElectronSplashScreen").Select(e => e.Value.Trim()).ToList();

        named.Should().Equal(@"Assets\Branding\splash.html");
        File.Exists(Path.Combine(ProjectFolder, named[0])).Should().BeTrue();
    }

    [Fact]
    public void Page_carries_everything_it_shows()
    {
        var page = ReadPage();

        // Only this one file is copied: a script file, a style sheet, a font or a picture beside it would be missing.
        page.Should().NotContainEquivalentOf("<script");
        page.Should().NotContainEquivalentOf("<link");
        page.Should().NotContainEquivalentOf("@import");
        Regex.Matches(page, @"https?://", RegexOptions.IgnoreCase).Should().BeEmpty("the page must not reach out to the network");

        var references = Regex.Matches(page, @"(?:src|href)\s*=\s*[""']([^""']*)|url\(\s*[""']?([^""')]*)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .ToList();
        references.Should().NotBeEmpty("the cat is embedded in the page");
        references.Should().OnlyContain(r => r.StartsWith("data:", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Page_says_what_is_happening_and_keeps_still_on_request()
    {
        var page = ReadPage();

        // The window's title is what Windows shows for it in Alt+Tab and the taskbar.
        page.Should().Contain("<title>DiffusionNexus Studio</title>");
        page.Should().Contain("role=\"status\"");
        page.Should().Contain("aria-label=\"DiffusionNexus Studio is starting\"");
        page.Should().Contain("prefers-reduced-motion");
    }

    private static string ReadPage() =>
        File.ReadAllText(Path.Combine(ProjectFolder, "Assets", "Branding", "splash.html"));

    private static string FindProjectFolder()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx")))
            root = Path.GetDirectoryName(root);

        if (root is null)
            throw new InvalidOperationException("The test must run from inside the repository.");

        return Path.Combine(root, "src", "DiffusionNexus.Studio.Electron");
    }
}
