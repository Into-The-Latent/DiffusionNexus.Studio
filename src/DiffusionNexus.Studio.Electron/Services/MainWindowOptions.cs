using ElectronNET.API.Entities;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The main window. Its own title bar is hidden: the app's 38 px header row takes its place, and
/// Windows draws the minimise / maximise / close buttons over the header's right end (Electron's
/// title-bar overlay). The header is draggable in CSS (<c>-webkit-app-region</c>), so the window
/// still moves by it. Out of Program.cs so a test can check it.
/// </summary>
public static class MainWindowOptions
{
    /// <summary>The header row's height; the overlay's caption buttons are drawn at the same height.</summary>
    public const int HeaderHeight = 38;

    /// <summary>
    /// The content area's colour, <c>--bg</c> in app.css. A window shows it until its page has painted,
    /// so nothing flashes white.
    /// </summary>
    public const string PageBackground = "#232324";

    public static BrowserWindowOptions Create()
    {
        var options = new BrowserWindowOptions
        {
            Title = "DiffusionNexus Studio",
            Icon = AppBranding.WindowIconPath,

            // Room for the 220 px sidebar plus the dataset page's 230 px side panel; the minimum
            // still fits a 1366-wide laptop screen.
            Width = 1280,
            Height = 800,
            MinWidth = 1000,
            MinHeight = 650,
            Center = true,

            TitleBarStyle = TitleBarStyle.hidden,

            // Makes Electron.NET load its Blazor preload script (scripts/blazor-preload.js), which takes
            // Node's `process` and `module` out of the page's globals: Electron.NET's setting for a
            // Blazor page. It has no say in when the window is shown.
            IsRunningBlazor = true,

            // Shown at once (#28). Electron.NET closes the start-up screen the moment this window is
            // created; a window kept hidden until its page was ready left the desktop empty for about
            // 0.6 s in between (measured 2026-12-12). The window comes up in the page's own background
            // colour instead, and the page paints into it.
            Show = true,
            BackgroundColor = PageBackground
        };

        // The app is Windows-only; the guard is what the platform analyzer needs to see.
        if (OperatingSystem.IsWindows())
        {
            options.AutoHideMenuBar = true;

            // Same colours as the header (#181818 pane, #e6e6e6 text), so the caption buttons look
            // like part of it.
            options.TitleBarOverlay = new TitleBarOverlay
            {
                Color = "#181818",
                SymbolColor = "#e6e6e6",
                Height = HeaderHeight
            };
        }

        return options;
    }

    /// <summary>
    /// The undocked image viewer's window: the same title-bar overlay, its own size and title. No
    /// start-up screen stands in for it, so it stays hidden until its page is painted (the host shows
    /// it from OnReadyToShow).
    /// </summary>
    public static BrowserWindowOptions ForViewer()
    {
        var options = Create();
        options.Show = false;
        options.Title = "DiffusionNexus Studio · Viewer";
        options.Width = 1100;
        options.Height = 800;
        options.MinWidth = 700;
        options.MinHeight = 500;
        return options;
    }
}
