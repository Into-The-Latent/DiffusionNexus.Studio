using System.Globalization;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Installations;

/// <summary>Which version an installation is, as its git says (#168). Only git's own files are read: no program is started for it. What cannot be told is null.</summary>
public static partial class GitVersion
{
    /// <param name="folder">The installation's folder; its git may be in a folder of its package.</param>
    /// <returns>"v0.50.0", "main @ 1a2b3c4" or "1a2b3c4".</returns>
    public static string? Of(string folder, InstallationKind kind)
    {
        try
        {
            // One folder may hold several programs.
            string?[] folders = [folder, kind == InstallationKind.ComfyUi ? Path.Combine(folder, "ComfyUI") : null, kind == InstallationKind.AiToolkit ? InstallationFolder.ToolkitRoot(folder) : InstallationFolder.ProgramRoot(folder)];
            return folders.OfType<string>().Select(f => GitOf(f)).FirstOrDefault(g => g is not null) is { } git ? Read(git) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static string? GitOf(string folder)
    {
        var git = Path.Combine(folder, ".git");
        if (Directory.Exists(git)) return git;

        const string Elsewhere = "gitdir:";
        return TextOf(git) is { } text && text.StartsWith(Elsewhere, StringComparison.Ordinal) && Path.Combine(folder, text[Elsewhere.Length..].Trim()) is var there && Directory.Exists(there) ? there : null;
    }

    private static string? Read(string git)
    {
        const string Branch = "ref: refs/heads/";
        if (TextOf(Path.Combine(git, "HEAD")) is not { } head) return null;

        // A worktree has its own HEAD, and the branches and tags of the one it belongs to.
        if (TextOf(Path.Combine(git, "commondir")) is { Length: > 0 } common) git = Path.Combine(git, common);

        var packed = Packed(git);
        var branch = head.StartsWith(Branch, StringComparison.Ordinal) && !head.Contains("..", StringComparison.Ordinal) ? head[Branch.Length..] : null;
        var commit = branch is null ? head : TextOf(Path.Combine(git, "refs", "heads", branch.Replace('/', Path.DirectorySeparatorChar))) ?? packed.GetValueOrDefault($"refs/heads/{branch}");
        if (commit is null || !Commit().IsMatch(commit)) return null;

        return TagOf(git, commit, packed) ?? (branch is null ? commit[..7] : $"{branch} @ {commit[..7]}");
    }

    private static string? TagOf(string git, string commit, Dictionary<string, string> packed)
    {
        const string Tags = "refs/tags/";
        var loose = Path.Combine(git, "refs", "tags");
        var all = packed.Where(p => p.Key.StartsWith(Tags, StringComparison.Ordinal)).ToDictionary(p => p.Key[Tags.Length..], p => p.Value);
        if (Directory.Exists(loose))
        {
            // One that lies there by itself is the newer one.
            foreach (var file in Directory.EnumerateFiles(loose, "*", SearchOption.AllDirectories)) all[Path.GetRelativePath(loose, file).Replace('\\', '/')] = TextOf(file) ?? "";
        }

        // "latest" is no version, and may be at another commit tomorrow. Of "v2.0.0-RC" and "v2.0.0" the second one came out.
        return all.Where(t => t.Value == commit).Select(t => t.Key).Where(t => VersionName().IsMatch(t))
            .OrderByDescending(t => t.Split('-')[0], StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering)).ThenBy(t => t.Length).FirstOrDefault();
    }

    // "<commit> <name>", and under an annotated tag "^<the commit it is about>".
    private static Dictionary<string, string> Packed(string git)
    {
        Dictionary<string, string> all = [];
        var path = Path.Combine(git, "packed-refs");
        if (!File.Exists(path)) return all;

        string? last = null;
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith('^') && last is not null) all[last] = line[1..].Trim();
            else if (!line.StartsWith('#') && line.IndexOf(' ') is > 0 and var at) all[last = line[(at + 1)..].Trim()] = line[..at];
        }

        return all;
    }

    private static string? TextOf(string file) => new FileInfo(file) is { Exists: true, Length: < 10_000 } ? File.ReadAllText(file).Trim() : null;

    [GeneratedRegex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$")]
    private static partial Regex Commit();

    [GeneratedRegex("^v?[0-9]", RegexOptions.IgnoreCase)]
    private static partial Regex VersionName();
}
