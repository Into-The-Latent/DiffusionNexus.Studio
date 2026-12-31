namespace DiffusionNexus.Studio.Core.Installations;

/// <summary>What Windows is told to start a program.</summary>
/// <param name="CommandLine">For cmd.exe, behind its own name.</param>
/// <param name="Variables">What is different from Studio's own variables; null: not there.</param>
/// <param name="PathFirst">What comes first in PATH.</param>
public sealed record LaunchCommand(string CommandLine, string Folder, IReadOnlyDictionary<string, string?> Variables, string? PathFirst = null);

/// <summary>How an installation is started (#166).</summary>
public static class LaunchPlan
{
    /// <summary>The script's path goes over in a variable: cmd replaces %…% also between quotes, but only once.</summary>
    internal const string ScriptVariable = "DNX_STARTED_SCRIPT";

    private static readonly string[] OfAnotherPython =
    [
        "PYTHONPATH", "PYTHONHOME", "PYTHON", "PYTHONSTARTUP", "PYTHONUSERBASE", "PIP_CONFIG_FILE", "PIP_REQUIRE_VIRTUALENV", "VIRTUAL_ENV", "CONDA_PREFIX", "CONDA_DEFAULT_ENV",
        "PYENV_ROOT", "PYENV_VERSION"
    ];

    /// <summary>Asks the disk.</summary>
    /// <param name="isInPath">Whether Windows finds a program of this name.</param>
    /// <exception cref="InstallationException">It cannot be started, and why.</exception>
    public static LaunchCommand For(Installation installation, Func<string, bool> isInPath)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(isInPath);
        if (!Path.IsPathFullyQualified(installation.Folder) || !Directory.Exists(installation.Folder)) throw new InstallationException("Its folder is not there.");

        // Python writes into a file only now and then, and in Windows' old letters, where the first emoji ends the program.
        var variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["PYTHONUNBUFFERED"] = "1", ["PYTHONIOENCODING"] = "utf-8" };
        if (installation.Script is { Length: > 0 } script) return OfScript(installation.Folder, script, variables);
        if (installation.Kind != InstallationKind.AiToolkit) throw new InstallationException("Nobody has said yet what it is started with.");

        return OfToolkit(installation.Folder, isInPath, variables);
    }

    private static LaunchCommand OfScript(string folder, string script, Dictionary<string, string?> variables)
    {
        var path = Path.GetFullPath(Path.Combine(folder, script));

        // One up is ComfyUI's own package.
        var (own, above) = (Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))));
        var isOwn = path.StartsWith(own + '\\', StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetDirectoryName(path), above, StringComparison.OrdinalIgnoreCase);
        if (!isOwn || Path.GetExtension(path).ToLowerInvariant() is not (".bat" or ".cmd" or ".exe")) throw new InstallationException("Studio starts only scripts and programs of the installation's own folder.");
        if (!File.Exists(path)) throw new InstallationException($"What it is started with is not there any more: {script}.");

        variables[ScriptVariable] = path;
        return new LaunchCommand($"/d /v:off /s /c \"\"%{ScriptVariable}%\"\"", Path.GetDirectoryName(path)!, variables);
    }

    // What its own script does, without the second window and the browser.
    private static LaunchCommand OfToolkit(string folder, Func<string, bool> isInPath, Dictionary<string, string?> variables)
    {
        if (InstallationFolder.ToolkitPage(folder) is not { } page) throw new InstallationException("AI-Toolkit's page (the folder ui) is not in its folder.");
        if (!isInPath("npm.cmd")) throw new InstallationException("AI-Toolkit needs Node.js, and Studio does not find it on this PC. If you have just installed it, restart Studio.");

        foreach (var name in OfAnotherPython) variables[name] = null;
        variables["GIT_LFS_SKIP_SMUDGE"] = "1";
        variables["BROWSER"] = "none";

        // The one AI-Toolkit itself looks for first. Without one it says so itself.
        var environment = new[] { ".venv", "venv" }.Select(v => Path.Combine(Path.GetDirectoryName(page)!, v)).FirstOrDefault(v => Directory.Exists(Path.Combine(v, "Scripts")));
        if (environment is not null) variables["VIRTUAL_ENV"] = environment;
        return new LaunchCommand("/d /s /c \"npm run build_and_start\"", page, variables, environment is null ? null : Path.Combine(environment, "Scripts"));
    }
}
