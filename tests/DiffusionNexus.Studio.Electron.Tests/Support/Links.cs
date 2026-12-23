using System.Diagnostics;
using FluentAssertions;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Junctions and hard links in a test's temp folder. Neither needs elevation, unlike a symbolic link. One that cannot be made fails the test.</summary>
internal static class Links
{
    /// <summary>A second way to a folder.</summary>
    public static string Junction(string link, string target)
    {
        Mklink("/J", link, target);
        new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint).Should().BeTrue("the test needs the junction");
        return link;
    }

    /// <summary>A second name of a file.</summary>
    public static string HardLink(string link, string target)
    {
        Mklink("/H", link, target);
        File.Exists(link).Should().BeTrue("the test needs the hard link");
        return link;
    }

    private static void Mklink(string kind, string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", kind, link, target },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, "mklink said: {0}", error);
    }
}
