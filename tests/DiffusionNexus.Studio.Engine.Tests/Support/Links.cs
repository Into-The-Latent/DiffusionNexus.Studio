using System.Diagnostics;
using FluentAssertions;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

internal static class Links
{
    /// <summary>A link from one folder to another, as Explorer's users make them: it needs no rights.</summary>
    public static async Task MakeAsync(string link, string target)
    {
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true })!;
        await made.WaitForExitAsync();
        Directory.Exists(link).Should().BeTrue();
    }
}
