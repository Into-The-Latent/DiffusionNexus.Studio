using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>Why a folder may not be added to a folder list (#42).</summary>
public enum FolderRefusal
{
    None,
    Blank,
    AlreadyListed,
    InsideListed,
    ContainsListed,
}

/// <summary>
/// What may be added to a LoRA, model or gallery folder list (#42, #73). A folder inside a listed one, or one that holds a
/// listed one, would show its files twice. Entries that an imported list already holds nested are left as they are: the
/// rule applies to adding.
/// </summary>
public static class FolderListEdit
{
    /// <summary>Whether <paramref name="candidate"/> may be added to <paramref name="listed"/>.</summary>
    public static FolderRefusal CanAdd(IEnumerable<string> listed, string? candidate) => CanAdd(listed, candidate, out _);

    /// <summary>
    /// As <see cref="CanAdd(IEnumerable{string}, string?)"/>, and <paramref name="other"/> is the listed folder the
    /// refusal is about, as the list spells it ("" for none), for <see cref="Text"/>. The same folder wins over a folder
    /// it is inside, and that over one it contains.
    /// </summary>
    public static FolderRefusal CanAdd(IEnumerable<string> listed, string? candidate, out string other)
    {
        ArgumentNullException.ThrowIfNull(listed);
        other = "";
        if (string.IsNullOrWhiteSpace(candidate)) return FolderRefusal.Blank;

        // An empty entry an older file holds is no folder: it claims nothing (and "" would hold every \\server path).
        var folders = listed.Where(folder => !string.IsNullOrWhiteSpace(folder)).ToList();
        (FolderRefusal Refusal, Func<string, bool> Applies)[] rules =
        [
            (FolderRefusal.AlreadyListed, folder => FolderPaths.Same(candidate, folder)),
            (FolderRefusal.InsideListed, folder => FolderPaths.IsInside(candidate, folder)),
            (FolderRefusal.ContainsListed, folder => FolderPaths.IsInside(folder, candidate)),
        ];
        foreach (var (refusal, applies) in rules)
        {
            if (folders.FirstOrDefault(applies) is { } match)
            {
                other = match;
                return refusal;
            }
        }

        return FolderRefusal.None;
    }

    /// <summary>The sentence for the page; "" for <see cref="FolderRefusal.None"/>.</summary>
    public static string Text(FolderRefusal refusal, string other) => refusal switch
    {
        FolderRefusal.Blank => "Choose a folder.",
        FolderRefusal.AlreadyListed => "This folder is already in the list.",
        FolderRefusal.InsideListed => $"This folder is inside {other}, which is already in the list.",
        FolderRefusal.ContainsListed => $"This folder contains {other}, which is already in the list.",
        _ => "",
    };
}
