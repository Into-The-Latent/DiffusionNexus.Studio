using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using FluentAssertions;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Runs one of the scripts of <c>TestData</c> in plain Node and reads the JSON it writes. Electron.NET's build runs npm, so whoever builds Studio has Node.</summary>
internal static class NodeScript
{
    /// <param name="script">Its path below <c>TestData</c>.</param>
    public static async Task<T> RunAsync<T>(string script, string workingFolder, params string[] arguments)
    {
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workingFolder
        };
        start.Environment.Remove("NODE_OPTIONS");
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "TestData", script));
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var node = new Process { StartInfo = start };
        try
        {
            node.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"This test needs Node.js: \"node\" could not be started ({ex.Message}). Building Studio needs it too.", ex);
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            var (output, error) = (node.StandardOutput.ReadToEndAsync(limit.Token), node.StandardError.ReadToEndAsync(limit.Token));
            await node.WaitForExitAsync(limit.Token);
            node.ExitCode.Should().Be(0, "node said: {0}", await error);
            return JsonSerializer.Deserialize<T>(await output, JsonSerializerOptions.Web)!;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"Node did not finish {script} within 60 seconds.");
        }
        finally
        {
            // This very process, by its handle.
            if (!node.HasExited) node.Kill();
        }
    }
}
