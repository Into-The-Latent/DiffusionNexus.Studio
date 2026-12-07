using System.Collections.Concurrent;
using ElectronNET.API;
using ElectronNET.API.Entities;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>
/// The undocked viewer's Electron window: one per session, on the route /viewer/{id} of this app's
/// own local server. Its ✕ ends the session; an ended session closes its window; docking closes the
/// window but keeps the session.
/// </summary>
public sealed class ElectronViewerWindowHost(IServer server) : IViewerWindowHost
{
    private const int Gap = 8;

    private readonly ConcurrentDictionary<Guid, BrowserWindow> _windows = new();

    // Per window, not per session: an old window's late OnClosed must never touch a newer window.
    private readonly ConcurrentDictionary<int, byte> _closingForDock = new();

    public bool IsAvailable => true;

    public async Task OpenAsync(ViewerSession session)
    {
        if (_windows.TryGetValue(session.Id, out var open))
        {
            open.Focus();
            return;
        }

        if (session.IsClosed) return;

        var main = ElectronNET.API.Electron.WindowManager.BrowserWindows.FirstOrDefault(w => !_windows.Values.Contains(w));
        var window = await ElectronNET.API.Electron.WindowManager.CreateWindowAsync(MainWindowOptions.ForViewer(), BaseUrl() + "/viewer/" + session.Id);
        var entry = new KeyValuePair<Guid, BrowserWindow>(session.Id, window);
        _windows[session.Id] = window;

        // Subscribed at once, before any further await: the session may end, or the window close,
        // while it is still being placed.
        window.OnReadyToShow += () => window.Show();
        window.OnClosed += () =>
        {
            _windows.TryRemove(entry);

            // Its own ✕ ends the viewer; closing it to dock back does not.
            if (!_closingForDock.TryRemove(window.Id, out _)) session.Close();
        };
        session.Closed += () =>
        {
            if (_windows.TryRemove(entry)) window.Close();
        };

        try
        {
            await PlaceBesideAsync(window, main);
        }
        catch (Exception)
        {
            // Where it opens is not worth failing over: Electron's default position stands.
        }

        // Ended during the awaits (Esc in the docked viewer, the page went away): close what just opened.
        if (session.IsClosed && _windows.TryRemove(entry)) window.Close();
    }

    public Task CloseAsync(ViewerSession session)
    {
        if (_windows.TryRemove(session.Id, out var window))
        {
            _closingForDock[window.Id] = 0;
            window.Close();
        }

        return Task.CompletedTask;
    }

    // This app's own address; the window loads its /viewer/{id} page from it.
    private string BaseUrl()
    {
        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses
            .FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("The app's local server has no http address.");

        // Kestrel may listen on "http://[::]:port" or "http://0.0.0.0:port": the window needs a real host.
        var uri = new Uri(address.Replace("[::]", "localhost").Replace("0.0.0.0", "localhost").Replace("+", "localhost").Replace("*", "localhost"));
        return $"{uri.Scheme}://{uri.Host}:{uri.Port}";
    }

    // Beside the main window when a screen has room there (right first, then left); otherwise centred
    // on the main window's own screen. Electron's default would centre it on the primary screen, which
    // may be another monitor than the one the user works on (found on screen, 2026-12-07).
    private static async Task PlaceBesideAsync(BrowserWindow window, BrowserWindow? main)
    {
        if (main is null) return;

        var options = MainWindowOptions.ForViewer();
        var bounds = await main.GetBoundsAsync();
        foreach (var x in new[] { bounds.X + bounds.Width + Gap, bounds.X - options.Width - Gap })
        {
            var candidate = new Rectangle { X = x, Y = bounds.Y, Width = options.Width, Height = options.Height };
            var display = await ElectronNET.API.Electron.Screen.GetDisplayMatchingAsync(candidate);
            if (Fits(candidate, display.WorkArea))
            {
                window.SetBounds(candidate);
                return;
            }
        }

        var own = (await ElectronNET.API.Electron.Screen.GetDisplayMatchingAsync(bounds)).WorkArea;
        var width = Math.Min(options.Width, own.Width);
        var height = Math.Min(options.Height, own.Height);
        window.SetBounds(new Rectangle
        {
            X = own.X + (own.Width - width) / 2,
            Y = own.Y + (own.Height - height) / 2,
            Width = width,
            Height = height
        });
    }

    private static bool Fits(Rectangle r, Rectangle area) =>
        r.X >= area.X && r.Y >= area.Y && r.X + r.Width <= area.X + area.Width && r.Y + r.Height <= area.Y + area.Height;
}
