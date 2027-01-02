using System.Globalization;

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

        if (IsWindowsOwn(name)) return "Windows keeps this name for itself.";
        if (taken.Contains(name, StringComparer.OrdinalIgnoreCase)) return "There is already one with this name.";
        return null;
    }

    /// <summary>A name Windows takes for a device. "con.txt" is the console too.</summary>
    public static bool IsWindowsOwn(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Reserved.Contains(name.Split('.')[0].Trim());
    }

    /// <summary>The name for a dataset of what was dropped (#157): that of the one folder or ZIP file, with a number when it is taken. Empty when there is none that could be used.</summary>
    public static string Proposed(IReadOnlyList<string> paths, IReadOnlyCollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(taken);

        if (paths.Count != 1) return "";

        // A folder may have a dot in its name: only the endings a dataset knows make it a file.
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(paths[0]));
        if (DatasetFiles.IsImage(name) || DatasetFiles.IsVideo(name) || DatasetFiles.IsCaption(name)) return "";
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name = name[..^4];

        // The folder of a version says nothing: its dataset does.
        else if (name.Length > 1 && name[0] is 'V' or 'v' && name.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0 && Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(paths[0]))) is { Length: > 0 } above) name = above;

        name = Cut(name, MaxLength);
        if (WhyNot(name, []) is not null) return "";

        var free = name;
        for (var number = 2; taken.Contains(free, StringComparer.OrdinalIgnoreCase); number++)
        {
            var end = string.Create(CultureInfo.InvariantCulture, $" {number}");
            free = Cut(name, MaxLength - end.Length) + end;
        }

        return free;
    }

    // Never through the middle of a character, and never so that it ends with what Windows does not allow there.
    private static string Cut(string name, int most)
    {
        if (name.Length <= most) return name;

        var starts = StringInfo.ParseCombiningCharacters(name);
        return name[..starts.Last(s => s <= most)].TrimEnd(' ', '.');
    }
}
