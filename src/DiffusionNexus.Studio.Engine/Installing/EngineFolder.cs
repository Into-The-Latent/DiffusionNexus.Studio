using System.Text.RegularExpressions;
using DiffusionNexus.Installer.SDK.Services.Installation.Utilities;
using DiffusionNexus.Studio.Engine.Catalog;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>Where the parts of an engine lie in its folder, and what can be done with whole folders. Links are never followed: what they lead to is not the engine's.</summary>
internal static partial class EngineFolder
{
    private static readonly EnumerationOptions Everything = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
    };

    public static string Comfy(string folder) => Path.Combine(folder, "ComfyUI");

    public static string PythonFolder(string folder) => Path.Combine(Comfy(folder), "venv");

    public static string Python(string folder) => Path.Combine(PythonFolder(folder), "Scripts", "python.exe");

    public static string NodePacks(string folder) => Path.Combine(Comfy(folder), "custom_nodes");

    /// <summary>The folders of the node packs the entry installs, as Git names them.</summary>
    public static IEnumerable<string> NodePacksOf(EngineEntry entry) =>
        entry.Configuration.GitRepositories.Select(r => PathNormalizer.GetRepositoryName(r.Url)).Where(name => name.Length > 0);

    public static string Models(string folder) => Path.Combine(Comfy(folder), "models", "LLM");

    /// <summary>As ComfyUI writes it itself; null: it does not.</summary>
    public static string? ComfyVersion(string folder)
    {
        try
        {
            return VersionLine().Match(File.ReadAllText(Path.Combine(Comfy(folder), "comfyui_version.py"))) is { Success: true } line ? line.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static IEnumerable<FileInfo> Files(string folder) =>
        Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", Everything) : [];

    public static long Measure(string folder, CancellationToken ct = default)
    {
        long bytes = 0;
        foreach (var file in Files(folder))
        {
            ct.ThrowIfCancellationRequested();
            bytes += file.Length;
        }

        return bytes;
    }

    public static bool HoldsSomething(string folder) => Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();

    /// <summary>Deletes a folder for good, also Git's read-only files. A link in it is removed, and what it leads to stays.</summary>
    /// <param name="last">
    /// A file at its top that goes when all the rest is gone: the note, which says that all of it is Studio's, also behind a link. Without one a folder that
    /// is a link itself is somebody's own, and only the link goes.
    /// </param>
    /// <returns>What Windows did not let go, each with its reason.</returns>
    public static IReadOnlyList<string> Delete(string folder, string? last = null)
    {
        var kept = new List<string>();
        var root = new DirectoryInfo(folder);
        if (last is null && IsLink(root))
        {
            Try(folder, Directory.Delete);
            return kept;
        }

        Try(folder, _ => Empty(root, last));
        if (last is not null && kept.Count == 0) Try(Path.Combine(folder, last), File.Delete);
        if (kept.Count == 0) Try(folder, Directory.Delete);
        return kept;

        void Empty(DirectoryInfo directory, string? but)
        {
            foreach (var entry in directory.GetFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
            {
                if (but is not null && entry.Name.Equals(but, StringComparison.OrdinalIgnoreCase)) continue;

                if (entry is DirectoryInfo sub)
                {
                    Try(sub.FullName, path =>
                    {
                        if (!IsLink(sub)) Empty(sub, null);

                        // What is still in it has been told by its own name.
                        if (IsLink(sub) || !HoldsSomething(path)) Directory.Delete(path);
                    });
                }
                else
                {
                    Try(entry.FullName, path =>
                    {
                        if (entry.Attributes.HasFlag(FileAttributes.ReadOnly)) entry.Attributes = FileAttributes.Normal;
                        File.Delete(path);
                    });
                }
            }
        }

        static bool IsLink(DirectoryInfo directory) => directory.Attributes.HasFlag(FileAttributes.ReparsePoint);

        void Try(string path, Action<string> delete)
        {
            try
            {
                delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                kept.Add($"{path}: {ex.Message}");
            }
        }
    }

    /// <summary>The files another program has open, ten at most.</summary>
    public static IReadOnlyList<string> Held(string folder) => [.. Files(folder).Select(f => f.FullName).Where(IsHeld).Take(10)];

    /// <summary>Whether somebody has it open. Not one that is not there.</summary>
    public static bool IsHeld(string path)
    {
        try
        {
            using var alone = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    [GeneratedRegex("""^__version__\s*=\s*["']([^"']+)["']""", RegexOptions.Multiline)]
    private static partial Regex VersionLine();
}
