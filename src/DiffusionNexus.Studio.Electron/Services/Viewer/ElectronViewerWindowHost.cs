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
    private readonly ConcurrentDictionary<Guid, byte> _closingForDock = new();

    public bool IsAvailable => true;

    public async Task OpenAsync(ViewerSession session)
    {
        if (_windows.TryGetValue(session.Id, out var open))
        {
            open.Focus();
            return;
        }

        var main = ElectronNET.API.Electron.WindowManager.BrowserWindows.FirstOrDefault(w => !_windows.Values.Contains(w));
        var window = await ElectronNET.API.Electron.WindowManager.CreateWindowAsync(MainWindowOptions.ForViewer(), BaseUrl() + "/viewer/" + session.Id);
        _windows[session.Id] = window;

        await PlaceBesideAsync(window, main);
        window.OnReadyToShow += () => window.Show();

        window.OnClosed += () =>
        {
            _windows.TryRemove(session.Id, out _);

            // Its own ✕ ends the viewer; closing it to dock back does not.
            if (!_closingForDock.TryRemove(session.Id, out _)) session.Close();
        };

        session.Closed += () =>
        {
            if (_windows.TryRemove(session.Id, out var w)) w.Close();
        };
    }

    public Task CloseAsync(ViewerSession session)
    {
        if (_windows.TryRemove(session.Id, out var window))
        {
            _closingForDock[session.Id] = 0;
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

    // Beside the main window when the screen has room there (right first, then left); otherwise the
    // window keeps Electron's centred default.
    private static async Task PlaceBesideAsync(BrowserWindow window, BrowserWindow? main)
    {
        if (main is null) return;

        var options = MainWindowOptions.ForViewer();
        var bounds = await main.GetBoundsAsync();
        foreach (var x in new[] { bounds.X + bounds.Width + Gap, bounds.X - options.Width - Gap })
        {
            var candidate = new Rectangle { X = x, Y = bounds.Y, Width = options.Width, Height = options.Height };
            var display = await ElectronNET.API.Electron.Screen.GetDisplayMatchingAsync(candidate);
            var area = display.WorkArea;
            if (candidate.X >= area.X && candidate.Y >= area.Y
                && candidate.X + candidate.Width <= area.X + area.Width
                && candidate.Y + candidate.Height <= area.Y + area.Height)
            {
                window.SetBounds(candidate);
                return;
            }
        }
    }
}
