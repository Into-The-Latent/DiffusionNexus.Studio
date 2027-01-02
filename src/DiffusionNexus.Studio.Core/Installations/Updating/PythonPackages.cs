using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Installations.Updating;

/// <summary>
/// The Python packages of an installation. Every rule here is the old app's and was learnt there on real AI-Toolkits; its issues 689 (an update that left packages which do not fit together) and 691
/// (packages that a held file left half deleted) are named where they count.
/// </summary>
/// <param name="code">The folder with requirements.txt.</param>
/// <param name="markFolder">Where the mark lies that they are not all in yet.</param>
internal sealed partial class PythonPackages(string code, PythonPlace python, string markFolder, IUpdateTools tools)
{
    /// <summary>The old app's own name for it: both may work on one AI-Toolkit.</summary>
    public const string PendingMark = "diffusion-nexus-packages-pending.txt";

    // Updates of the old app up to its issue 689 left it in a version that keeps the older "transformers" from loading. The requirements bring it back if they need it.
    private const string Leftover = "kernels";

    // The requirements ask for a commit of it, not for a version.
    private const string FromGit = "diffusers";

    private const string Info = ".dist-info", Header = "Python.h";

    // These would send the packages to another Python or folder.
    private static readonly string[] OfAnotherPython =
    [
        "PYTHONPATH", "PYTHONHOME", "PYTHON", "PYTHONSTARTUP", "PYTHONUSERBASE", "PIP_CONFIG_FILE", "PIP_REQUIRE_VIRTUALENV", "VIRTUAL_ENV", "CONDA_PREFIX", "CONDA_DEFAULT_ENV", "PYENV_ROOT", "PYENV_VERSION",
        "PIP_PYTHON", "PIP_TARGET", "PIP_PREFIX", "PIP_ROOT", "UV_PYTHON", "UV_SYSTEM_PYTHON", "UV_TARGET", "UV_PREFIX"
    ];

    private readonly Dictionary<string, string?> _variables = VariablesFor(python);
    private string _tool = python.Python;
    private bool _isUv;

    public static UpdateFinding Unfinished { get; } = new("Its Python packages are not all in yet.");

    public static string Done(string folder, InstallationKind kind) => GitVersion.Of(folder, kind) is { } version ? $"It is up to date now: {version}." : "It is up to date now.";

    private string Requirements => Path.Combine(code, "requirements.txt");

    public bool HasRequirements => File.Exists(Requirements);

    public bool IsPending => File.Exists(Path.Combine(markFolder, PendingMark));

    /// <summary>Only files are looked at. Without requirements an update would not touch the leftover, and would be offered for ever.</summary>
    public bool NeedUpdate => IsPending || HasRequirements && HasLeftover();

    /// <summary>From before they are touched until they are in: also after a crash.</summary>
    public void Mark(bool isPending)
    {
        var mark = Path.Combine(markFolder, PendingMark);
        try
        {
            if (isPending) File.WriteAllText(mark, "DiffusionNexus Studio has not finished updating the Python packages.");
            else File.Delete(mark);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            tools.Tell($"{mark}: {ex.Message}");
        }
    }

    /// <summary>The uv that came with it, else its pip, else the uv of the PC.</summary>
    public async Task FindToolAsync(CancellationToken cancellationToken)
    {
        string?[] own = [python.Environment is { } environment ? Path.Combine(environment, "Scripts", "uv.exe") : null, Path.Combine(code, ".uv", "uv.exe")];
        if (python.Environment is not null && own.OfType<string>().FirstOrDefault(File.Exists) is { } uv) (_tool, _isUv) = (uv, true);
        else if (!(await tools.AskAsync(Call(python.Python, "-m", "pip", "--version"), cancellationToken).ConfigureAwait(false)).IsGood)
        {
            // An environment that was made by uv may have no pip.
            if (python.Environment is null || !(await tools.AskAsync(Call("uv", "--version"), cancellationToken).ConfigureAwait(false)).IsGood)
                throw new UpdateProblemException("Neither pip nor uv was found for its Python, so its packages could not be updated with the code. Nothing was changed.");

            (_tool, _isUv) = ("uv", true);
        }
    }

    /// <summary>What the requirements ask for, and nothing beside it.</summary>
    public async Task InstallAsync(CancellationToken cancellationToken)
    {
        if (!(await PipAsync(cancellationToken, ["install", .. NoProgress, "-r", Requirements]).ConfigureAwait(false)).IsGood) throw NotIn();
    }

    /// <summary>
    /// Takes out what the requirements would leave in the wrong version. uv swaps a changed commit by itself; pip keeps the old one while the version's number stays the same. Nothing starts without that
    /// package, so it does not go when the very same one would come back.
    /// </summary>
    public async Task TakeOutAsync(CancellationToken cancellationToken)
    {
        string[] gone = _isUv || IsTheCommitAskedFor() ? [Leftover] : [FromGit, Leftover];
        if (!(await PipAsync(cancellationToken, ["uninstall", .. _isUv ? Array.Empty<string>() : ["-y"], .. gone]).ConfigureAwait(false)).IsGood) throw NotIn();
    }

    /// <summary>
    /// Puts back what an earlier update left half deleted because a file was held (the old app's issue 691), in exactly its version: neither uv nor pip says that such a package is broken, and uv stops at
    /// one. What the requirements bring back anyway is only cleared away.
    /// </summary>
    public async Task RepairAsync(CancellationToken cancellationToken)
    {
        var broughtBack = BroughtBack();
        foreach (var package in Broken())
        {
            if (package is not { HasWhole: false, IsFromIndex: true } || package.Index is null && broughtBack.Contains(package.Name)) continue;

            string[] how = _isUv ? ["install", "--no-deps", "--reinstall-package", package.Name] : ["install", .. NoProgress, "--no-deps", "--ignore-installed"];
            if (!(await PipAsync(cancellationToken, [.. how, .. package.Index is { } index ? new[] { "--index-url", index } : [], $"{package.Name}=={package.Version}"]).ConfigureAwait(false)).IsGood) Break(package.Name);
        }

        ClearAway(broughtBack);
    }

    /// <summary>The last step: the mark goes, unless another update could mend something.</summary>
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        ClearAway([]);
        var broken = Broken().Where(p => !p.HasWhole).ToList();
        Mark(broken.Any(p => p.IsFromIndex));
        foreach (var package in broken) tools.Tell($"Half deleted: {package.Name} {package.Version}{(package.IsFromIndex ? null : " (it did not come from PyPI, so install it again yourself)")}");

        // It does not see that the code of a package is gone.
        var check = await PipAsync(cancellationToken, ["check"]).ConfigureAwait(false);
        if (broken.Count > 0) throw new UpdateProblemException("Some of its Python packages are half deleted and could not be repaired. Close everything that uses it, then update it again.");
        if (check.IsGood) return;

        foreach (var line in Misfits(check.All)) tools.Tell(line);
        throw new UpdateProblemException("The code and the packages are new, but the packages do not fit together, so a training may not start. The console names them.");
    }

    /// <summary>
    /// An environment the installer made from its own Python looks for Python.h where nothing has put it. Some packages then compile nothing, and some trainings stop before their first step. Copies the
    /// headers of the Python it was made from. For every usual environment there is nothing to do, and a copy that fails must not end the update.
    /// </summary>
    public async Task AddHeadersAsync(CancellationToken cancellationToken)
    {
        if (python.Environment is not { } environment) return;

        // As JSON, so that a folder's name with special letters arrives whole.
        var answer = await tools.AskAsync(Call(python.Python, "-c", "import json,sysconfig;print(json.dumps(sysconfig.get_paths()['include']))"), cancellationToken).ConfigureAwait(false);
        try
        {
            if (!answer.IsGood || answer.Output.Trim() is not { Length: > 0 } said || JsonSerializer.Deserialize<string>(said) is not { } include) return;

            var target = Path.GetFullPath(include);
            if (!target.StartsWith(Path.GetFullPath(environment) + '\\', StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(target, Header))) return;

            var home = File.ReadLines(Path.Combine(environment, "pyvenv.cfg")).Select(l => l.Split('=', 2, StringSplitOptions.TrimEntries)).FirstOrDefault(p => p is ["home", _])?[1];
            if (home is null || Path.Combine(home, "include") is var source && !File.Exists(Path.Combine(source, Header))) return;

            // Python.h stands for all of them, so it comes last: a copy that ended halfway is made again.
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(source, f)).OrderBy(f => f.Equals(Header, StringComparison.OrdinalIgnoreCase)))
            {
                var copy = Path.Combine(target, file);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(Path.Combine(source, file), copy, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            tools.Tell($"The missing Python headers could not be added: {ex.Message}");
        }
    }

    private string[] NoProgress => _isUv ? [] : ["--progress-bar", "off"];

    private static UpdateProblemException NotIn() => new("The code is new, but its Python packages could not be installed. Update it again; the console says what went wrong.");

    private Task<ToolAnswer> PipAsync(CancellationToken cancellationToken, string[] arguments) =>
        tools.RunAsync(Call(_tool, [.. _isUv ? new[] { "pip" } : ["-u", "-m", "pip"], .. arguments]), cancellationToken);

    private ToolCall Call(string program, params string[] arguments) => new(program, code, _variables, arguments);

    private static Dictionary<string, string?> VariablesFor(PythonPlace python)
    {
        var variables = OfAnotherPython.ToDictionary(n => n, _ => (string?)null, StringComparer.OrdinalIgnoreCase);
        variables["PYTHONUNBUFFERED"] = "1";
        variables["PYTHONIOENCODING"] = "utf-8";

        // What lies in the user's own Python folder is not in this one, whatever pip thinks. And not only taken out: "user = true" in the PC's pip.ini would count then.
        variables["PYTHONNOUSERSITE"] = "1";
        variables["PIP_USER"] = "0";

        // Some of them come from git, which pip and uv call themselves: it asks nobody, and leaves big files alone.
        variables["GIT_TERMINAL_PROMPT"] = "0";
        variables["GCM_INTERACTIVE"] = "Never";
        variables["GIT_LFS_SKIP_SMUDGE"] = "1";

        // What has to be built calls programs that came as packages, "ninja" or "cmake".
        var beside = Path.GetDirectoryName(python.Python)!;
        variables["PATH"] = string.Join(';', python.Environment is null ? [beside, Path.Combine(beside, "Scripts")] : new[] { beside }) + $";{System.Environment.GetEnvironmentVariable("PATH")}";
        if (python.Environment is not { } environment) return variables;

        variables["VIRTUAL_ENV"] = environment;

        // uv goes by it before it looks at VIRTUAL_ENV.
        variables["UV_PYTHON"] = python.Python;
        return variables;
    }

    // ---------- what is installed ----------

    private DirectoryInfo Installed => new(Path.Combine(Path.GetDirectoryName(python.Environment is null ? python.Python : Path.GetDirectoryName(python.Python)!)!, "Lib", "site-packages"));

    private IEnumerable<IGrouping<string, DirectoryInfo>> Infos() =>
        (Installed is { Exists: true } installed ? installed.GetDirectories("*" + Info) : []).Where(i => InfoName().IsMatch(i.Name)).GroupBy(i => Plain(InfoName().Match(i.Name).Groups["name"].Value));

    // Those with an info that has no RECORD.
    private List<BrokenPackage> Broken()
    {
        List<BrokenPackage> found = [];
        try
        {
            foreach (var infos in Infos().OrderBy(i => i.Key, StringComparer.Ordinal))
            {
                // The newest first: the older ones are from updates before.
                var broken = infos.Where(i => !File.Exists(Path.Combine(i.FullName, "RECORD"))).OrderByDescending(i => i.LastWriteTimeUtc).ToList();
                if (broken.Count > 0) found.Add(new BrokenPackage(infos.Key, broken, infos.Except(broken).Any(i => File.Exists(Path.Combine(i.FullName, "METADATA")))));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            tools.Tell($"The installed packages could not be looked at: {ex.Message}");
        }

        return found;
    }

    // Beside a whole one the folder is that one's, and only the old info goes. Else it goes with its code, and only when it comes back right after.
    private void ClearAway(HashSet<string> broughtBack)
    {
        foreach (var package in Broken())
        {
            if (package.HasWhole)
            {
                foreach (var info in package.Infos) TakeAway([info.FullName]);
            }
            else if (broughtBack.Contains(package.Name) && package.Index is null)
            {
                var its = Path.Combine(Installed.FullName, package.Name);
                TakeAway([.. Directory.Exists(its) ? [its] : Array.Empty<string>(), .. package.Infos.Select(i => i.FullName)]);
            }
        }
    }

    // All of them or none: an info without its code would count as installed. Moving a folder works as a whole or not at all, so a held file leaves nothing half deleted.
    private void TakeAway(string[] folders)
    {
        var away = Path.Combine(python.Environment ?? Installed.FullName, $"diffusion-nexus-removed-{Guid.NewGuid():N}");
        List<string> moved = [];
        try
        {
            Directory.CreateDirectory(away);
            foreach (var folder in folders)
            {
                Directory.Move(folder, Path.Combine(away, Path.GetFileName(folder)));
                moved.Add(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var isBack = true;
            foreach (var folder in moved)
            {
                try { Directory.Move(Path.Combine(away, Path.GetFileName(folder)), folder); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    // It stays where it is now, and is not deleted.
                    isBack = false;
                    tools.Tell($"{folder} lies in {away} now: {back.Message}");
                }
            }

            tools.Tell($"{string.Join(", ", folders)}: {ex.Message}");
            if (!isBack) return;
        }

        try { Directory.Delete(away, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { tools.Tell($"{away}: {ex.Message}"); }
    }

    // uv puts the info there first and can then stop at a file that is held: its RECORD would hide that code is missing.
    private void Break(string package)
    {
        try
        {
            foreach (var info in Infos().Where(i => i.Key == package).SelectMany(i => i)) File.Delete(Path.Combine(info.FullName, "RECORD"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            tools.Tell($"{package}: {ex.Message}");
        }
    }

    // Its requirements.txt names a file beside it.
    private IEnumerable<string> Asked() => Directory.EnumerateFiles(code, "requirements*.txt").SelectMany(File.ReadLines).Where(l => !l.TrimStart().StartsWith('#'));

    private HashSet<string> BroughtBack() => [Leftover, FromGit, .. Asked().Select(l => Plain(PackageName().Match(l).Value.Trim()))];

    private bool IsTheCommitAskedFor()
    {
        try
        {
            // uv and pip write down there what a package came from.
            return InfoOf(FromGit) is { } info && (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(info.FullName, "direct_url.json")))?["vcs_info"]?["commit_id"] is { Length: > 0 } commit
                && Asked().Any(l => l.Contains(FromGit, StringComparison.OrdinalIgnoreCase) && l.Contains($"@{commit}", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    // "transformers" names the bound, but only for an optional part of itself, so "pip check" passes over it.
    private bool HasLeftover()
    {
        try
        {
            if (InfoOf(Leftover) is not { } leftover || InfoOf("transformers") is not { } transformers) return false;
            if (File.ReadLines(Path.Combine(transformers.FullName, "METADATA")).Select(l => Bound().Match(l)).FirstOrDefault(m => m.Success) is not { } bound) return false;

            var compared = Number(leftover.Name[(Leftover.Length + 1)..]).CompareTo(Number(bound.Groups["version"].Value));
            return bound.Groups["same"].Length > 0 ? compared > 0 : compared >= 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A whole one counts before one that is half deleted.
    private DirectoryInfo? InfoOf(string package) =>
        Installed is { Exists: true } installed ? installed.EnumerateDirectories($"{package}-*{Info}").OrderByDescending(i => File.Exists(Path.Combine(i.FullName, "RECORD")) && File.Exists(Path.Combine(i.FullName, "METADATA"))).FirstOrDefault() : null;

    private static List<string> Misfits(string check)
    {
        string[] marks = [" requires ", " has requirement ", " is not supported on this platform", " was built for a different platform", " has multiple installed distributions"];
        List<string> lines = [.. check.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        var misfits = lines.Where(l => l.StartsWith("- ", StringComparison.Ordinal) || marks.Any(m => l.Contains(m, StringComparison.Ordinal))).ToList();
        return misfits.Count > 0 ? misfits : lines;
    }

    private static string Plain(string package) => Separators().Replace(package, "_").ToLowerInvariant();

    // 0.9 is 0.9.0.
    private static Version Number(string text)
    {
        int[] parts = [.. Numbers().Match(text).Value.Split('.').Select(p => int.TryParse(p, out var number) ? number : 0), 0, 0, 0];
        return new Version(parts[0], parts[1], parts[2]);
    }

    private sealed record BrokenPackage(string Name, IReadOnlyList<DirectoryInfo> Infos, bool HasWhole)
    {
        public string Version { get; } = InfoName().Match(Infos[0].Name).Groups["version"].Value;

        /// <summary>Where a build for a graphics card comes from: PyPI would bring back one that does not use it.</summary>
        public string? Index => PyTorchBuild().Match(Version) is { Success: true } build ? $"https://download.pytorch.org/whl/{(Version.Contains(".dev", StringComparison.Ordinal) ? "nightly/" : null)}{build.Groups[1].Value}" : null;

        /// <summary>Else it came from git or a file, and PyPI may have another one of that version.</summary>
        public bool IsFromIndex { get; } = !File.Exists(Path.Combine(Infos[0].FullName, "direct_url.json"));
    }

    // One that begins with "~" is what pip has moved away, and is nobody's business.
    [GeneratedRegex(@"^(?<name>[A-Za-z0-9][A-Za-z0-9._-]*)-(?<version>[A-Za-z0-9.!+_]+)\.dist-info$")]
    private static partial Regex InfoName();

    [GeneratedRegex(@"\+(cu\d+|cpu|xpu|rocm[\d.]+)$")]
    private static partial Regex PyTorchBuild();

    [GeneratedRegex(@"^\s*[A-Za-z0-9][A-Za-z0-9._-]*")]
    private static partial Regex PackageName();

    [GeneratedRegex("[-_.]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"^\d+(\.\d+)*")]
    private static partial Regex Numbers();

    [GeneratedRegex($@"^Requires-Dist: {Leftover}\b[^;]*?<(?<same>=?)\s*(?<version>\d+(\.\d+)*)")]
    private static partial Regex Bound();
}
