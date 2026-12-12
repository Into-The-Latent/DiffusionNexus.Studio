namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The local server answers only to the loopback names Studio's own windows load. It listens on loopback only, but
/// without host filtering a page in the user's browser whose domain is rebound to 127.0.0.1 would be same-origin with
/// it and could read the library, run the cleanup or start an import.
/// </summary>
/// <remarks>
/// The names, from ElectronNET.Core 0.7.0 and this app: the main window loads <c>http://localhost:{port}</c>
/// (<c>WindowManager.CreateWindowAsync</c>'s default URL), the server binds <c>http://127.0.0.1:0</c>
/// (<c>UseElectron</c>, no fixed port), and an undocked viewer loads the server's own address
/// (<see cref="Viewer.ElectronViewerWindowHost"/>), so 127.0.0.1 or, for a wildcard address, localhost. [::1] is the
/// same machine by IPv6. A new window on another name must be added here, or it gets 400.
/// </remarks>
public static class LocalHosts
{
    /// <summary>The value of <c>AllowedHosts</c>, which ASP.NET Core's host filtering reads (ports are not part of it).</summary>
    public const string Allowed = "localhost;127.0.0.1;[::1]";

    /// <summary>Sets <c>AllowedHosts</c>: called by Program.cs before <c>Build()</c>, and by its test.</summary>
    public static WebApplicationBuilder AnswerOnlyLocalHosts(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Configuration["AllowedHosts"] = Allowed;
        return builder;
    }
}
