using System.Net.NetworkInformation;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>Whether a program's page is there yet. The seam the tests replace.</summary>
public interface ILocalPages
{
    /// <summary>Whether anything answers at this address of this PC. Never throws, and takes a few seconds at most.</summary>
    Task<bool> AnswersAsync(string address);

    /// <summary>Whether anybody has the port of this address, also one who is too busy to answer. Never throws, and takes no time.</summary>
    bool IsTaken(string address);
}

/// <inheritdoc/>
public sealed class LocalPages : ILocalPages, IDisposable
{
    private readonly HttpClient _http;

    // Straight to this PC: a proxy would answer in the program's place.
    public LocalPages() : this(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
    }

    internal LocalPages(HttpMessageHandler handler) => _http = new(handler) { Timeout = TimeSpan.FromSeconds(2) };

    public async Task<bool> AnswersAsync(string address)
    {
        // Windows tries a closed port again and again for two seconds, and knows at once whether anybody listens there.
        if (!IsTaken(address)) return false;

        try
        {
            using var answer = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            return true;
        }
        catch (HttpRequestException ex)
        {
            // Its own certificate, which this PC does not trust: somebody is there.
            return ex.HttpRequestError == HttpRequestError.SecureConnectionError;
        }
        catch (Exception ex) when (ex is OperationCanceledException or UriFormatException or InvalidOperationException)
        {
            return false;
        }
    }

    public bool IsTaken(string address)
    {
        try
        {
            return Uri.TryCreate(address, UriKind.Absolute, out var uri) && IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == uri.Port);
        }
        catch (NetworkInformationException)
        {
            // Windows does not say: then it is asked.
            return true;
        }
    }

    public void Dispose() => _http.Dispose();
}
