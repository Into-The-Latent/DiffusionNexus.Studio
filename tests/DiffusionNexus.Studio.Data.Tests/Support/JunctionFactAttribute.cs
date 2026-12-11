using System.Diagnostics;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Support;

/// <summary>
/// A test that needs a real directory junction. Skipped, with the reason, where one cannot be made (a file system
/// without reparse points); <c>mklink /J</c> needs no elevation, so on NTFS it runs.
/// </summary>
internal sealed class JunctionFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> CanCreate = new(Probe);

    public JunctionFactAttribute()
    {
        if (!CanCreate.Value)
            Skip = "A directory junction cannot be created in the temp folder here.";
    }

    /// <summary>Makes <paramref name="link"/> a junction to <paramref name="target"/>; false when that failed.</summary>
    public static bool Create(string link, string target)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe")
            {
                ArgumentList = { "/c", "mklink", "/J", link, target },
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
                return false;

            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0
                && Directory.Exists(link)
                && new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool Probe()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dn-studio-junction-probe-{Guid.NewGuid():N}");
        try
        {
            var target = Path.Combine(folder, "target");
            Directory.CreateDirectory(target);
            return Create(Path.Combine(folder, "link"), target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
