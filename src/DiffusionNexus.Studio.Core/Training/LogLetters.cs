using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>
/// Which letters AI-Toolkit can write into a training's log. It opens that file without saying how letters are written, so Python takes Windows' own code page, and prints the job's name into it first:
/// a letter that page does not have ends the training at once.
/// </summary>
internal static partial class LogLetters
{
    private const int Utf8 = 65001;

    /// <summary>The first letter it cannot write; null: it can write all.</summary>
    /// <param name="codePage">Null: this PC's.</param>
    public static string? FirstUnknown(string text, int? codePage = null)
    {
        if (PageOf(codePage) is not { } page) return null;

        foreach (var letter in text.EnumerateRunes())
        {
            if (Written(letter, page) != letter.ToString()) return letter.ToString();
        }

        return null;
    }

    /// <summary>The same with letters it can write: the nearest one ("Ł" is "L"), or "_". It is for a name of a file, so no other letter comes into it that such a name cannot have.</summary>
    /// <inheritdoc cref="FirstUnknown"/>
    public static string Plain(string text, int? codePage = null)
    {
        if (PageOf(codePage) is not { } page || FirstUnknown(text, codePage) is null) return text;

        // The nearest letter of a wide colon is the plain one, which no file name can have.
        var plain = string.Concat(text.EnumerateRunes().Select(r => Written(r, page) is var there && there.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? there : "_"));
        return Underscores().Replace(plain, "_").TrimStart('_');
    }

    // The page's own nearest letter, or "?".
    private static string Written(Rune letter, Encoding page) => page.GetString(page.GetBytes(letter.ToString()));

    private static Encoding? PageOf(int? codePage) => (codePage ?? (int)GetACP()) is var number && number == Utf8 ? null : CodePagesEncodingProvider.Instance.GetEncoding(number);

    [GeneratedRegex("_{2,}")]
    private static partial Regex Underscores();

    [DllImport("kernel32.dll")]
    private static extern uint GetACP();
}
