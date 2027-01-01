namespace DiffusionNexus.Studio.Core.Installations.Updating;

/// <summary>The Python a program runs with.</summary>
/// <param name="Python">Its python.exe.</param>
/// <param name="Environment">The environment it belongs to; null: it came with the program's package.</param>
internal sealed record PythonPlace(string Python, string? Environment)
{
    private static readonly string[] Packaged = ["python_embeded", "python_embedded"];

    /// <summary>The environment in this folder; null: there is none.</summary>
    public static PythonPlace? InEnvironment(string folder) =>
        new[] { ".venv", "venv" }.Select(v => Path.Combine(folder, v)).Select(v => new PythonPlace(Path.Combine(v, "Scripts", "python.exe"), v)).FirstOrDefault(p => File.Exists(p.Python));

    /// <summary>That of the installation's package, else an environment beside the code, else the one of the package around it.</summary>
    /// <param name="folder">The installation's.</param>
    /// <param name="code">The one with the code, which may be below it.</param>
    public static PythonPlace? OfPackage(string folder, string code) =>
        InPackage(folder, folder == code ? Packaged : [.. Packaged, "python"]) ?? InEnvironment(code) ?? (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(code)) is { } above ? InPackage(above, Packaged) : null);

    private static PythonPlace? InPackage(string folder, string[] names) => names.Select(n => Path.Combine(folder, n, "python.exe")).FirstOrDefault(File.Exists) is { } python ? new PythonPlace(python, null) : null;
}
