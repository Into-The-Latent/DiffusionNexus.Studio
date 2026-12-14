namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// Whether a name can be a dataset's folder. Checked before any name a user typed becomes part of a path, so it can
/// never point outside the folder it is meant for.
/// </summary>
public static class DatasetNames
{
    private const int MaxLength = 100;

    private static readonly HashSet<string> Reserved = new(
        [
            "CON", "PRN", "AUX", "NUL",
            .. Enumerable.Range(0, 10).Select(i => $"COM{i}"),
            .. Enumerable.Range(0, 10).Select(i => $"LPT{i}"),
        ], StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when the name can be used; else the reason as a sentence.</summary>
    /// <param name="taken">The names that are there already, compared as Windows does: ignoring case.</param>
    public static string? WhyNot(string name, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(taken);

        if (name.Trim().Length < 2) return "A name has at least 2 characters.";
        if (name.Length > MaxLength) return $"A name has at most {MaxLength} characters.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "A name cannot contain \\ / : * ? \" < > |";
        if (name != name.Trim() || name.EndsWith('.')) return "A name cannot begin or end with a space, or end with a dot.";
        if (name.StartsWith('.')) return "A name cannot begin with a dot.";

        // Windows takes "con.txt" for the console too.
        if (Reserved.Contains(name.Split('.')[0].Trim())) return "Windows keeps this name for itself.";
        if (taken.Contains(name, StringComparer.OrdinalIgnoreCase)) return "There is already one with this name.";
        return null;
    }
}
