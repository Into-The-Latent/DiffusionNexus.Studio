using System.Runtime.Versioning;
using DiffusionNexus.Studio.Electron.Services;
using ElectronNET.API.Entities;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The window's title bar is the app's header (slice 2): Electron hides its own and Windows draws
/// the minimise / maximise / close buttons over the right end of the 38 px header row.
/// </summary>
[SupportedOSPlatform("windows")] // the app and its CI are Windows-only; the overlay colours are Windows/Linux API
public class MainWindowOptionsTests
{
    [Fact]
    public void Create_hides_the_title_bar_and_overlays_the_caption_buttons()
    {
        var options = MainWindowOptions.Create();

        options.TitleBarStyle.Should().Be(TitleBarStyle.hidden);
        options.TitleBarOverlay.Should().NotBeNull();
        options.TitleBarOverlay!.Color.Should().Be("#181818");
        options.TitleBarOverlay.SymbolColor.Should().Be("#e6e6e6");
        options.TitleBarOverlay.Height.Should().Be(MainWindowOptions.HeaderHeight);
        MainWindowOptions.HeaderHeight.Should().Be(38);
    }

    [Fact]
    public void Create_sets_the_window_size_and_title()
    {
        var options = MainWindowOptions.Create();

        options.Width.Should().Be(1280);
        options.Height.Should().Be(800);
        options.MinWidth.Should().Be(1000);
        options.MinHeight.Should().Be(650);
        options.Title.Should().Be("DiffusionNexus Studio");
    }

    // #28: the start-up screen closes the moment the main window is created. A window that stayed hidden until
    // its page was ready left the desktop empty for about 0.6 s in between (measured 2026-12-12), so the main
    // window shows at once, in the page's own background colour, and the page paints into it.
    [Fact]
    public void Create_shows_the_main_window_at_once_in_the_pages_background_colour()
    {
        var options = MainWindowOptions.Create();

        options.IsRunningBlazor.Should().BeTrue();
        options.Show.Should().BeTrue();
        options.BackgroundColor.Should().Be("#232324");
    }

    // Slice 5: the undocked viewer's window.
    [Fact]
    public void ForViewer_window_options()
    {
        var options = MainWindowOptions.ForViewer();

        options.Title.Should().Be("DiffusionNexus Studio · Viewer");
        (options.Width, options.Height, options.MinWidth, options.MinHeight).Should().Be((1100, 800, 700, 500));
        options.TitleBarStyle.Should().Be(TitleBarStyle.hidden);
        options.TitleBarOverlay!.Height.Should().Be(38);

        // No start-up screen stands in for this window: it stays hidden until its page is painted.
        options.Show.Should().BeFalse();
        options.BackgroundColor.Should().Be("#232324");
    }
}
