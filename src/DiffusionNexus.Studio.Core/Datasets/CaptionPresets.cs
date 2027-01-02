using System.Globalization;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>A way to write captions the user has given a name (#173). Not the trigger word: that belongs to a dataset.</summary>
/// <param name="MostWords">Null: as many as the model likes.</param>
/// <param name="LeaveOut">Words separated by commas.</param>
public sealed record CaptionPreset(string Name, string Instruction, int? MostWords, string LeaveOut)
{
    public bool Is(CaptionDialogSetting setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return setting.Instruction.Trim() == Instruction.Trim() && setting.MostWords == MostWords && setting.LeaveOut.Trim() == LeaveOut.Trim();
    }
}

/// <summary>The user's own presets beside Studio's seven styles: which one a setting came from, and which names there may be.</summary>
public static class CaptionPresets
{
    public const int MostName = 60;

    // In place of the name of a deleted preset that another one has now: its text is nobody's own, as with the name.
    private const string Deleted = "";

    /// <summary>What the lists of the dialogs call the instruction the choices make.</summary>
    public const string Made = "Made from these choices";

    public static CaptionPreset? Find(IReadOnlyList<CaptionPreset> presets, string? name)
    {
        ArgumentNullException.ThrowIfNull(presets);
        return name is null ? null : presets.FirstOrDefault(p => IsSame(p.Name, name));
    }

    /// <summary>The preset a setting is, or was before it was changed; null: none that is still there.</summary>
    public static CaptionPreset? OriginOf(CaptionDialogSetting setting, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(setting);

        // It may have got another name since, or what was changed in it was saved under one. One nobody has picked may say the same as the choices make, and is not meant then.
        var named = Find(presets, setting.Preset);
        if (named?.Is(setting) == true) return named;

        return (setting.Preset is not null || CaptionStyles.NameOf(setting.Instruction) == CaptionStyles.Own ? presets.FirstOrDefault(p => p.Is(setting)) : null) ?? named;
    }

    /// <summary>"Portraits", "Portraits, changed", or what <see cref="CaptionStyles.NameOf"/> says.</summary>
    public static string NameOf(CaptionDialogSetting setting, IReadOnlyList<CaptionPreset> presets) =>
        OriginOf(setting, presets) is not { } origin ? CaptionStyles.NameOf(setting.Instruction) : origin.Is(setting) ? origin.Name : Changed(origin.Name);

    public static string Changed(string name) => $"{name}, changed";

    /// <summary>A text nobody has under a name: it would be lost when another one takes its place.</summary>
    public static bool IsOwn(CaptionDialogSetting setting, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return !string.IsNullOrWhiteSpace(setting.Instruction)
            && (OriginOf(setting, presets) is { } origin ? !origin.Is(setting) : CaptionStyles.NameOf(setting.Instruction) == CaptionStyles.Own);
    }

    /// <summary>
    /// A text that takes the place of the one that is kept as the user's own. Where one is kept, not one whose preset was deleted, and not a preset's of which only the number or the words to leave out are others: nobody has written a text then, and his
    /// own would be gone (#173, review round 1). Nor does a text the choices have made take the place of one he has written (round 2).
    /// </summary>
    /// <param name="kept">The text that is kept now; null: none.</param>
    public static bool TakesOwnPlace(CaptionDialogSetting setting, string? kept, IReadOnlyList<CaptionPreset> presets) =>
        IsOwn(setting, presets) && (kept is null || kept.Trim() == setting.Instruction.Trim()
            || (CaptionAsk.Of(setting.Instruction) is null || CaptionAsk.Of(kept) is not null)
                && (setting.Preset is null || OriginOf(setting, presets) is { } origin && origin.Instruction.Trim() != setting.Instruction.Trim()));

    /// <summary>The number and the words to leave out that belong to no preset and to no text of the user's own: the ones that are kept beside these, else the setting's.</summary>
    public static (WordLimit Limit, string LeaveOut) PlainOf(CaptionDialogSetting setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        var (ask, words, leaveOut) = setting.PlainLeaveOut is { } plain ? (null, setting.PlainMostWords, plain) : (CaptionAsk.Of(setting.Instruction), setting.MostWords, setting.LeaveOut);
        return (setting.PlainIsTyped is { } isTyped ? new WordLimit(words, isTyped) : WordLimit.Saved(ask, words), leaveOut);
    }

    private static CaptionDialogSetting WithPlainOf(this CaptionDialogSetting setting, CaptionDialogSetting from)
    {
        var (limit, leaveOut) = PlainOf(from);
        return setting with { PlainMostWords = limit.Words, PlainIsTyped = limit.IsTyped, PlainLeaveOut = leaveOut };
    }

    /// <summary>The next setting, which still knows what <paramref name="last"/> did: the last text of the user's own, and the number and the words to leave out that belong to no preset.</summary>
    public static CaptionDialogSetting After(this CaptionDialogSetting next, CaptionDialogSetting last, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(last);
        if (next.Preset is not null) next = next.WithPlainOf(last);
        return TakesOwnPlace(last, last.Own, presets)
            ? next with { Own = last.Instruction, OwnMostWords = last.MostWords, OwnLeaveOut = last.LeaveOut, OwnPreset = OriginOf(last, presets)?.Name }
            : next with { Own = last.Own, OwnMostWords = last.OwnMostWords, OwnLeaveOut = last.OwnLeaveOut ?? (last.Own is null ? null : PlainOf(last).LeaveOut), OwnPreset = last.OwnPreset };
    }

    /// <summary>What the dialog was left at, after a preset was changed: it is that preset still, and not its old text under "changed".</summary>
    /// <param name="before">The presets as they were.</param>
    /// <param name="isRenamed">It has another name and nothing else.</param>
    public static CaptionDialogSetting Follow(this CaptionDialogSetting last, IReadOnlyList<CaptionPreset> before, string from, CaptionPreset to, bool isRenamed)
    {
        ArgumentNullException.ThrowIfNull(last);
        ArgumentNullException.ThrowIfNull(to);
        last = last.Forget(before, to);
        if (OriginOf(last, before) is { } origin && IsSame(origin.Name, from))
        {
            if (last.Preset is null) last = last.WithPlainOf(last); // It was a text of no preset until now, and its number and words are the general ones.
            last = isRenamed ? last with { Preset = to.Name } : last with { Preset = to.Name, Instruction = to.Instruction, MostWords = to.MostWords, LeaveOut = to.LeaveOut };
        }

        return last.OwnPreset is { } own && IsSame(own, from) ? last with { OwnPreset = to.Name } : last;
    }

    /// <summary>What the dialog was left at, before a preset gets a name that only a deleted one had: it is not that one's, and its old text is not the new one's under "changed".</summary>
    /// <param name="before">The presets as they were.</param>
    public static CaptionDialogSetting Forget(this CaptionDialogSetting last, IReadOnlyList<CaptionPreset> before, CaptionPreset to)
    {
        ArgumentNullException.ThrowIfNull(last);
        ArgumentNullException.ThrowIfNull(to);
        if (Find(before, to.Name) is not null) return last;

        if (last.OwnPreset is { } own && IsSame(own, to.Name)) last = last with { OwnPreset = null };
        if (last.Preset is not { } name || !IsSame(name, to.Name) || to.Is(last)) return last;
        if (CaptionStyles.NameOf(last.Instruction) == CaptionStyles.Own) return last with { Preset = Deleted };

        // One of Studio's texts: the number and the words beside it were the deleted one's.
        var (limit, leaveOut) = PlainOf(last);
        return last with { Preset = null, MostWords = limit.For(CaptionAsk.Of(last.Instruction)).Words, LeaveOut = leaveOut, PlainMostWords = null, PlainIsTyped = null, PlainLeaveOut = null };
    }

    /// <summary>The same after a preset was deleted: the text that is kept as the user's own was made from none.</summary>
    public static CaptionDialogSetting WithoutOwnPreset(this CaptionDialogSetting last, string deleted)
    {
        ArgumentNullException.ThrowIfNull(last);
        return last.OwnPreset is { } own && IsSame(own, deleted) ? last with { OwnPreset = null } : last;
    }

    /// <summary>A name as it is saved: blanks that nobody can count are one.</summary>
    public static string Clean(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Why a preset cannot have that name; null: it can.</summary>
    /// <param name="renamed">The one that gets it; null: a new one.</param>
    public static string? WhyNotName(string name, IReadOnlyList<CaptionPreset> presets, string? renamed = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(presets);
        name = Clean(name);
        return LookOf(name).Length == 0 ? "Give it a name."
            : name.Length > MostName ? $"A name has {MostName} characters at most."
            : CaptionStyles.All.Any(s => IsSame(s.Name, name)) || IsSame(name, CaptionStyles.Own) || IsSame(name, Made) ? "One of Studio's own has that name. Choose another one."
            : presets.Any(p => IsSame(p.Name, name) && (renamed is null || !IsSame(p.Name, renamed))) ? "There is a preset of that name already. Choose another one."
            : presets.Any(p => renamed is null || !IsSame(p.Name, renamed) ? IsSame(Changed(p.Name), name) || IsSame(p.Name, Changed(name)) : false) ? "The list says “…, changed” itself when a preset was changed. Choose another name."
            : null;
    }

    private static bool IsSame(string a, string b) => string.Equals(LookOf(a), LookOf(b), StringComparison.OrdinalIgnoreCase);

    // What one sees of it: two names nobody can tell apart are one.
    private static string LookOf(string name)
    {
        var seen = new string([.. Clean(name).Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control))]).Trim();
        return seen.IsNormalized() ? seen : seen.Normalize();
    }
}
