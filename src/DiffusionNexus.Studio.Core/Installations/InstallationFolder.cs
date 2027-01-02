using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Installations;

/// <summary>What a look into a folder says.</summary>
/// <param name="Scripts">What it can be started with, from the folder on, the best one first.</param>
/// <param name="CanStartDirectly">An AI-Toolkit whose own page is there: Studio needs none of its scripts.</param>
/// <param name="Best">Which of them to propose; null: nobody can tell.</param>
/// <param name="Pictures">Where it puts its pictures; null: that folder is not there, or nobody knows.</param>
public sealed record FolderLook(InstallationKind Kind, IReadOnlyList<string> Scripts, bool CanStartDirectly, string? Best, string? Pictures)
{
    public static FolderLook Nothing { get; } = new(InstallationKind.Other, [], false, null, null);

    /// <summary>There is a start Studio can choose by itself.</summary>
    public bool CanStart => CanStartDirectly || Best is not null;
}

/// <summary>
/// Recognises an installation by its folder, as the old app's "Add Existing" did it: by the repository it came from, then by its files. It reads and changes nothing, and nothing in a folder
/// is an error: what cannot be read is not known.
/// </summary>
public static partial class InstallationFolder
{
    // F-This-Noise.bat ends every Node program on the PC. The installer puts it beside an AI-Toolkit.
    private static readonly string[] NoStart = ["F-This-Noise", "update", "install", "uninstall"];

    private static readonly string[] EmbeddedPythons = ["python_embeded", "python_embedded"];

    // Anywhere in the name, as a word of its own: "git_update", "comfy-install-windows", "KillPython".
    private static readonly string[] NoStartWords = ["update", "updater", "upgrade", "install", "installer", "reinstall", "uninstall", "uninstaller", "setup", "kill", "clean", "cleanup", "clear", "reset", "delete", "remove"];

    /// <summary>Whether a script does something else than start the program.</summary>
    public static bool IsNoStart(string script)
    {
        var name = Path.GetFileNameWithoutExtension(script);
        return NoStart.Any(n => name.StartsWith(n, StringComparison.OrdinalIgnoreCase)) || Words().Split(name).Any(w => NoStartWords.Contains(w, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Where its programs run from. A script one folder up is that of ComfyUI's own package, whose Python lies there too.</summary>
    public static IReadOnlyList<string> ProgramFolders(Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        var above = installation.Script?.StartsWith(@"..\", StringComparison.Ordinal) == true ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(installation.Folder)) : null;
        return above is null ? [installation.Folder] : [installation.Folder, .. EmbeddedPythons.Select(p => Path.Combine(above, p))];
    }

    public static FolderLook Look(string folder)
    {
        if (!IsThere(folder)) return FolderLook.Nothing;

        var kind = KindOf(folder);
        var (scripts, best) = ScriptsOf(folder, kind);
        return new FolderLook(kind, scripts, kind == InstallationKind.AiToolkit && ToolkitPage(folder) is not null, best, PicturesOf(folder, kind, scripts));
    }

    /// <summary>AI-Toolkit's own folder: this one, or the only one of its kind directly in it. Null: there is none.</summary>
    public static string? ToolkitRoot(string folder)
    {
        if (!IsThere(folder)) return null;
        if (IsToolkit(folder)) return folder;

        var below = FoldersOf(folder).Where(IsToolkit).Take(2).ToList();
        return below.Count == 1 ? below[0] : null;
    }

    /// <summary>The folder AI-Toolkit's page is started in.</summary>
    public static string? ToolkitPage(string folder) =>
        ToolkitRoot(folder) is { } root && Path.Combine(root, "ui") is var page && File.Exists(Path.Combine(page, "package.json")) ? page : null;

    private static bool IsThere(string? folder)
    {
        try { return Path.IsPathFullyQualified(folder ?? "") && Directory.Exists(folder); }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Where the program itself is: in this folder, or in the only one of its folders that holds one Studio knows, as in the installer's and the one-click packages. Null: nobody can tell.</summary>
    public static string? ProgramRoot(string folder)
    {
        if (!IsThere(folder)) return null;
        if (OwnKind(folder) != InstallationKind.Other) return folder;

        var below = FoldersOf(folder).Where(f => OwnKind(f) != InstallationKind.Other).Take(2).ToList();
        return below.Count == 1 ? below[0] : null;
    }

    /// <summary>Whether the folder is itself a program Studio knows. Its own folders are not looked into: this is asked of every folder on the way up, and those may hold thousands.</summary>
    public static bool IsProgram(string folder) => IsThere(folder) && OwnKind(folder) != InstallationKind.Other;

    private static InstallationKind KindOf(string folder) => ProgramRoot(folder) is { } root ? OwnKind(root) : InstallationKind.Other;

    private static InstallationKind OwnKind(string folder) => ByRepository(folder) is not InstallationKind.Other and var known ? known : ByFiles(folder);

    private static InstallationKind ByRepository(string folder)
    {
        var isOrigin = false;
        foreach (var line in LinesOf(Path.Combine(folder, ".git", "config")).Select(l => l.Trim()))
        {
            if (line.StartsWith('[')) isOrigin = line.Equals("[remote \"origin\"]", StringComparison.OrdinalIgnoreCase);
            else if (isOrigin && line.StartsWith("url", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') is > 0 and var sign) return OfRepository(line[(sign + 1)..]);
        }

        return InstallationKind.Other;
    }

    // Its own name alone: an extension is called after what it extends.
    private static InstallationKind OfRepository(string address)
    {
        var name = address.Trim().TrimEnd('/');
        name = name[(name.LastIndexOfAny(['/', ':', '\\']) + 1)..].ToLowerInvariant();
        if (name.EndsWith(".git", StringComparison.Ordinal)) name = name[..^4];
        return name switch
        {
            "ai-toolkit" => InstallationKind.AiToolkit,
            "comfyui" => InstallationKind.ComfyUi,
            "stable-diffusion-webui" => InstallationKind.Automatic1111,
            "fooocus" => InstallationKind.Fooocus,
            "invokeai" => InstallationKind.InvokeAi,
            "swarmui" or "stableswarmui" => InstallationKind.SwarmUi,
            "fluxgym" => InstallationKind.FluxGym,
            "ace-step" or "ace-step-1.5" => InstallationKind.AceStep,
            _ when name.StartsWith("stable-diffusion-webui-forge", StringComparison.Ordinal) || name.StartsWith("stable-diffusion-webui-reforge", StringComparison.Ordinal) => InstallationKind.Forge,
            _ => InstallationKind.Other
        };
    }

    private static InstallationKind ByFiles(string folder)
    {
        bool Has(params string[] parts) => parts.All(p => p.EndsWith('\\') ? Directory.Exists(Path.Combine(folder, p)) : File.Exists(Path.Combine(folder, p)));

        // Forge has Automatic1111's files too.
        if (Has(@"modules_forge\")) return InstallationKind.Forge;
        if (Has(@"modules\", "webui.py")) return InstallationKind.Automatic1111;
        if (Has(@"comfy\") || Has(@"comfy_extras\") || Has(@"ComfyUI\") && (Has(@"python_embeded\") || Has(@"python_embedded\"))) return InstallationKind.ComfyUi;
        if (Has("fooocus_version.py")) return InstallationKind.Fooocus;
        if (Has(@"invokeai\") || Has("invokeai.yaml") || Has("invoke.bat")) return InstallationKind.InvokeAi;
        if (Has(@"launchtools\", @"src\")) return InstallationKind.SwarmUi;
        if (Has(@"acestep\", "pyproject.toml")) return InstallationKind.AceStep;
        return IsToolkit(folder) ? InstallationKind.AiToolkit : InstallationKind.Other;
    }

    private static bool IsToolkit(string folder) => Directory.Exists(Path.Combine(folder, "toolkit")) && File.Exists(Path.Combine(folder, "run.py"));

    private static (List<string> All, string? Best) ScriptsOf(string folder, InstallationKind kind)
    {
        List<string> found = [.. FilesOf(folder).Select(f => Path.GetFileName(f)), .. FoldersOf(folder).SelectMany(FilesOf).Select(f => Path.GetRelativePath(folder, f))];

        // ComfyUI's own package has them beside the folder ComfyUI.
        if (found.Count == 0 && Path.GetDirectoryName(folder) is { } above && (Directory.Exists(Path.Combine(above, "python_embeded")) || Directory.Exists(Path.Combine(above, "python_embedded"))))
            found = [.. FilesOf(above).Select(f => Path.GetRelativePath(folder, f))];

        string[] best = kind switch
        {
            InstallationKind.AiToolkit => ["Start-AI-Toolkit.bat", "run.bat", "run_windows.bat"],
            InstallationKind.ComfyUi => ["run_nvidia_gpu.bat", "run_nvidia.bat"],
            InstallationKind.Forge => ["run_nvidia.bat", "webui-user.bat", "run.bat"],
            InstallationKind.Automatic1111 => ["run_nvidia.bat", "webui-user.bat", "run.bat"],
            InstallationKind.Fooocus => ["run_nvidia.bat", "run.bat"],
            InstallationKind.InvokeAi => ["invoke.bat"],
            InstallationKind.SwarmUi => ["launch-windows.bat"],
            InstallationKind.AceStep => ["Start-ACE-Step.bat", "start_gradio_ui.bat"],
            _ => ["run.bat", "start.bat"]
        };
        int Rank(string script) => Array.FindIndex(best, b => b.Equals(Path.GetFileName(script), StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? at : best.Length;

        List<string> all = [.. found.Where(s => !IsNoStart(s)).OrderBy(Rank).ThenBy(s => s.Contains('\\')).ThenBy(s => s, StringComparer.OrdinalIgnoreCase)];
        return (all, all.Count == 1 || all.Count > 0 && Rank(all[0]) < best.Length ? all[0] : null);
    }

    private static string? PicturesOf(string folder, InstallationKind kind, List<string> scripts)
    {
        if (kind == InstallationKind.ComfyUi && scripts.Select(s => SaidBy(Path.Combine(folder, s))).FirstOrDefault(s => s is not null) is { } said) return said;

        string[] usual = kind switch
        {
            InstallationKind.ComfyUi => ["output", @"ComfyUI\output"],
            InstallationKind.InvokeAi => [@"outputs\images"],
            InstallationKind.SwarmUi => ["Output"],
            InstallationKind.AiToolkit when ToolkitRoot(folder) is { } root => [Path.Combine(root, "output")],
            InstallationKind.Automatic1111 or InstallationKind.Forge or InstallationKind.Fooocus or InstallationKind.FluxGym => ["outputs"],
            _ => []
        };
        return usual.Select(u => Path.Combine(folder, u)).FirstOrDefault(IsThere);
    }

    // "--output-directory X:\pictures" or "--output-directory=…", in quotes or up to the next switch.
    private static string? SaidBy(string script)
    {
        const string Switch = "--output-directory";
        foreach (var line in LinesOf(script).Select(l => l.Trim()))
        {
            if (line.StartsWith("rem ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("::", StringComparison.Ordinal) || line.IndexOf(Switch, StringComparison.OrdinalIgnoreCase) is not (>= 0 and var at)) continue;

            var rest = line[(at + Switch.Length)..].TrimStart('=', ' ', '\t');
            var path = rest.StartsWith('"') ? rest[1..].Split('"')[0] : rest.Split(" --")[0].Trim();
            if (IsThere(path)) return path;
        }

        return null;
    }

    private static List<string> FilesOf(string folder) =>
        Try(() => Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".bat" or ".cmd").ToList());

    private static List<string> FoldersOf(string folder) => Try(() => Directory.EnumerateDirectories(folder).ToList());

    [GeneratedRegex("[^A-Za-z]+|(?<=[a-z])(?=[A-Z])")]
    private static partial Regex Words();

    // A script is a few lines. What is larger is none.
    private static List<string> LinesOf(string file) => Try(() => new FileInfo(file) is { Exists: true, Length: < 1_000_000 } ? File.ReadLines(file).ToList() : []);

    private static List<string> Try(Func<List<string>> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return []; }
    }
}
