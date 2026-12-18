namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// A file name from a source made safe for Windows, so nothing is ever written outside the target folder whatever the
/// source sends: <c>..\x</c>, <c>a/b</c>, <c>CON</c>, a trailing dot.
/// </summary>
public static class DownloadNames
{
    /// <summary>Used for a name that is empty once it is made safe.</summary>
    public const string Fallback = "download";

    private static readonly HashSet<string> Reserved = new(
        ["CON", "PRN", "AUX", "NUL",
         "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
         "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<char> Invalid = [.. Path.GetInvalidFileNameChars(), '<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>
    /// Only the last path part; invalid characters and control characters become <c>_</c>; no trailing dots or blanks;
    /// a reserved device name (<c>CON</c>, <c>NUL</c>, <c>COM1</c>, …, also with an extension) gets a <c>_</c> in front;
    /// empty becomes <see cref="Fallback"/>.
    /// </summary>
    public static string Safe(string? name)
    {
        var text = name ?? string.Empty;

        // The last part, whichever slash the source used.
        var slash = text.LastIndexOfAny(['/', '\\']);
        if (slash >= 0)
            text = text[(slash + 1)..];

        var chars = text.Select(c => Invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        text = WithoutLoneSurrogates(new string(chars)).Trim().TrimEnd('.', ' ');

        if (text.Length == 0)
            return Fallback;

        // Windows takes "CON.safetensors" for the device as well: the part before the first dot decides.
        var dot = text.IndexOf('.');
        var stem = dot < 0 ? text : text[..dot];
        if (Reserved.Contains(stem.TrimEnd(' ')))
            text = "_" + text;

        return text;
    }

    /// <summary>The longest full path of a download's state file (<c>&lt;file&gt;.part.json</c>) the queue lets come about.</summary>
    public const int MaxPathLength = 240;

    /// <summary>
    /// A collision suffix (a Civitai version id) made safe like a name: no slashes, no invalid characters, no dots or blanks
    /// at its ends; null when nothing is left.
    /// </summary>
    public static string? SafeSuffix(string? suffix)
    {
        if (string.IsNullOrWhiteSpace(suffix))
            return null;

        var chars = suffix.Select(c => c is '/' or '\\' || Invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        var text = new string(chars).Trim().Trim('.', ' ', '_');
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// The name shortened (its stem; the extension stays) so the file's part state, with any collision suffix the queue may
    /// add, stays within <see cref="MaxPathLength"/>. Null when the folder leaves no room for a stem of 8 characters.
    /// </summary>
    public static string? Fit(string safeName, string folder, string? suffix)
    {
        var extension = Path.GetExtension(safeName);
        var stem = Path.GetFileNameWithoutExtension(safeName);
        var folderLength = Path.GetFullPath(folder).TrimEnd('\\', '/').Length + 1;
        var suffixRoom = 1 + Math.Max(SafeSuffix(suffix)?.Length ?? 0, 4);
        var room = MaxPathLength - folderLength - ".part.json".Length - extension.Length - suffixRoom;
        if (room < 8)
            return null;

        if (stem.Length <= room)
            return safeName;

        // Cut between whole characters only: half an emoji would be stored as U+FFFD, and the job would lose its file.
        var cut = 0;
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(stem);
        while (elements.MoveNext())
        {
            var end = elements.ElementIndex + ((string)elements.Current).Length;
            if (end > room)
                break;
            cut = end;
        }

        var shortened = stem[..cut].TrimEnd('.', ' ');
        return (shortened.Length == 0 ? Fallback : shortened) + extension;
    }

    /// <summary>A surrogate without its other half becomes <c>_</c>: it cannot be stored, and a name must survive the list.</summary>
    private static string WithoutLoneSurrogates(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (char.IsHighSurrogate(chars[i]) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
            {
                i++;
                continue;
            }

            if (char.IsSurrogate(chars[i]))
                chars[i] = '_';
        }

        return new string(chars);
    }

    /// <summary>Whether the path lies directly in the folder (no part of it climbs out or goes deeper).</summary>
    public static bool LiesDirectlyIn(string path, string folder)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(path));
        return parent is not null
            && string.Equals(parent.TrimEnd('\\', '/'), Path.GetFullPath(folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }
}
