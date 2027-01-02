using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The start-up screen (#28): the page Electron.NET shows from the moment Electron is up until the main
/// window exists. Electron.NET copies only the one file the project names next to its host, so the page
/// has to carry everything it shows. These tests read the page's text; what it looks like on screen was
/// checked by hand.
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

        var references = Regex.Matches(page, @"(?:src|srcset|href)\s*=\s*[""']([^""']*)|url\(\s*[""']?([^""')]*)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .ToList();
        references.Should().NotBeEmpty("the cat is embedded in the page");
        references.Should().OnlyContain(r => r.StartsWith("data:", StringComparison.OrdinalIgnoreCase));
    }

    // Electron.NET closes the start-up window only when the main window is created. The window cannot be
    // closed, stays above every other window and has no taskbar button, so a card that never went away
    // would cover the middle of the screen for good when the .NET part fails before its window.
    [Fact]
    public void Card_fades_out_by_itself_after_a_generous_time()
    {
        var page = ReadPage();

        var card = Regex.Match(page, @"\.card\s*\{[^}]*\banimation:\s*give-up\s+[\d.]+s\s+(\d+)s\s+forwards", RegexOptions.Singleline);
        card.Success.Should().BeTrue("the card starts a give-up animation that keeps its end state");
        int.Parse(card.Groups[1].Value, CultureInfo.InvariantCulture).Should().BeInRange(30, 120,
            "long enough for a slow start, short enough that a failed start does not leave the card up");

        Regex.IsMatch(page, @"@keyframes\s+give-up\s*\{\s*to\s*\{[^}]*opacity:\s*0\b").Should().BeTrue();
    }

    [Fact]
    public void Page_has_a_name_a_label_and_a_rule_for_reduced_motion()
    {
        var page = ReadPage();

        // The window's title is what Windows shows for it in Alt+Tab (it has no taskbar button).
        page.Should().Contain("<title>DiffusionNexus Studio</title>");
        page.Should().Contain("aria-label=\"DiffusionNexus Studio is starting\"");
        Regex.IsMatch(page, @"@media\s*\(prefers-reduced-motion:\s*reduce\)\s*\{\s*\.dots span\s*\{[^}]*animation:\s*none")
            .Should().BeTrue("the dots stand still for a user who asked for less motion");
    }

    // A window shows MainWindowOptions.PageBackground until its page has painted. Were the two colours
    // different, every start would flash from one to the other.
    [Fact]
    public void Window_background_is_the_pages_background_colour()
    {
        var css = File.ReadAllText(Path.Combine(ProjectFolder, "wwwroot", "app.css"));

        var bg = Regex.Match(css, @"--bg:\s*(#[0-9a-fA-F]{6})\s*;");

        bg.Success.Should().BeTrue("app.css defines --bg as a six-digit colour");
        MainWindowOptions.PageBackground.Should().BeEquivalentTo(bg.Groups[1].Value);
    }

    private static string ReadPage() =>
        File.ReadAllText(Path.Combine(ProjectFolder, "Assets", "Branding", "splash.html"));

    internal static string FindProjectFolder()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx")))
            root = Path.GetDirectoryName(root);

        if (root is null)
            throw new InvalidOperationException("The test must run from inside the repository.");

        return Path.Combine(root, "src", "DiffusionNexus.Studio.Electron");
    }

    // The other way round the page asked for dnShell before it was there, now and then, and that ends a window.
    [Fact]
    public void TheShellsScript_IsLoadedBeforeBlazors()
    {
        var page = File.ReadAllText(Path.Combine(FindProjectFolder(), "Components", "App.razor"));

        page.IndexOf("Assets[\"shell.js\"]", StringComparison.Ordinal).Should().BePositive().And.BeLessThan(page.IndexOf("blazor.web.js\"]", StringComparison.Ordinal));
    }
}
