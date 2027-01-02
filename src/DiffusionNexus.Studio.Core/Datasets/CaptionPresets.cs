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

    /// <summary>What the lists call the second text that is kept when it is not known what it was made from (#163).</summary>
    public const string Another = "Another own instruction";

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

    /// <summary>What a kept text was made from, as it is called now; null: that preset is gone, and another one may get its name.</summary>
    /// <param name="from"><see cref="KeptCaption.From"/>, or <see cref="CaptionDialogSetting.OwnPreset"/>.</param>
    public static string? FromNow(string? from, IReadOnlyList<CaptionPreset> presets) => Find(presets, from)?.Name ?? Studios.FirstOrDefault(s => s == from);

    /// <summary>"Portraits, changed", "Made from these choices, changed": what the lists call the text that is kept beside the user's own one (#163), which is never what they call that one.</summary>
    /// <param name="from"><see cref="KeptCaption.From"/>.</param>
    /// <param name="own">What the user's own one is called.</param>
    public static string OtherNameOf(string? from, string own, IReadOnlyList<CaptionPreset> presets)
    {
        var name = FromNow(from, presets);
        return name is null || IsSame(Changed(name), own) ? Another : Changed(name);
    }

    /// <summary>A text nobody has under a name: it would be lost when another one takes its place.</summary>
    public static bool IsOwn(CaptionDialogSetting setting, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return !string.IsNullOrWhiteSpace(setting.Instruction)
            && (OriginOf(setting, presets) is { } origin ? !origin.Is(setting) : CaptionStyles.NameOf(setting.Instruction) == CaptionStyles.Own);
    }

    /// <summary>
    /// A text that takes the place of the one that is kept, as the user's own or beside it (#163: which of the two it is follows from where the text came from). Where one is kept, not one whose preset was deleted, and not a preset's of which only the number or the words to leave out are others: nobody has written a text then, and his
    /// own would be gone (#173, review round 1). Nor does a text the choices have made take the place of one he has written (round 2).
    /// </summary>
    /// <param name="kept">The text that is kept now; null: none.</param>
    public static bool TakesOwnPlace(CaptionDialogSetting setting, string? kept, IReadOnlyList<CaptionPreset> presets) =>
        IsOwn(setting, presets) && (kept is null || kept.Trim() == setting.Instruction.Trim()
            || (CaptionAsk.Of(setting.Instruction) is null || CaptionAsk.Of(kept) is not null)
                && (setting.Preset is null || OriginOf(setting, presets) is { } origin && origin.Instruction.Trim() != setting.Instruction.Trim()));

    /// <summary>Whether somebody has written a text that is kept: not one of ticks, and not a preset's with only another number. Such a one gives way to the next text and never pushes it beside itself (#163, review round 2).</summary>
    /// <param name="from">The preset it was made from; null: none.</param>
    public static bool IsWritten(string text, string? from, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(text);
        return CaptionAsk.Of(text) is null && Find(presets, from)?.Instruction.Trim() != text.Trim();
    }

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

    /// <summary>The next setting, which still knows what <paramref name="last"/> did: the last text of the user's own and the one beside it, and the number and the words to leave out that belong to no preset.</summary>
    public static CaptionDialogSetting After(this CaptionDialogSetting next, CaptionDialogSetting last, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(last);
        if (next.Preset is not null) next = next.WithPlainOf(last);
        next = next with { Own = last.Own, OwnMostWords = last.OwnMostWords, OwnLeaveOut = last.OwnLeaveOut ?? (last.Own is null ? null : PlainOf(last).LeaveOut), OwnPreset = last.OwnPreset, Other = last.Other };

        // Any other text than the user's own one stands beside it, when he has written that one.
        var (text, origin) = (last.Instruction.Trim(), OriginOf(last, presets)?.Name);
        if (last.Own is null || last.Own.Trim() == text || last.Other?.Instruction.Trim() != text && !IsWritten(last.Own, last.OwnPreset, presets))
            return TakesOwnPlace(last, last.Own, presets) ? next with { Own = last.Instruction, OwnMostWords = last.MostWords, OwnLeaveOut = last.LeaveOut, OwnPreset = origin } : next;

        return TakesOwnPlace(last, last.Other?.Instruction, presets)
            ? next with { Other = new KeptCaption(last.Instruction, last.MostWords, last.LeaveOut, origin ?? (last.Other?.Instruction.Trim() == text ? last.Other.From : null)) } : next;
    }

    /// <summary>
    /// Captions are written with it (#163): a text that stood beside the user's own one is his own from now on, so no slip that comes later costs it, and what was his own stands beside it. Not a text nobody has written: a preset with another number or
    /// other ticks.
    /// </summary>
    public static CaptionDialogSetting WrittenWith(this CaptionDialogSetting setting, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return setting is { Own: { } own, Other: { } other } && other.Instruction.Trim() == setting.Instruction.Trim() && TakesOwnPlace(setting, own, presets)
            ? setting with
            {
                Own = other.Instruction, OwnMostWords = other.MostWords, OwnLeaveOut = other.LeaveOut, OwnPreset = Find(presets, other.From)?.Name,
                Other = new KeptCaption(own, setting.OwnMostWords, setting.OwnLeaveOut ?? PlainOf(setting).LeaveOut, setting.OwnPreset),
            }
            : setting;
    }

    private static CaptionDialogSetting WithKeptFrom(this CaptionDialogSetting last, string from, string? to)
    {
        if (last.OwnPreset is { } own && IsSame(own, from)) last = last with { OwnPreset = to };
        return last.Other is { From: { } other } && IsSame(other, from) ? last with { Other = last.Other with { From = to } } : last;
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

        return last.WithKeptFrom(from, to.Name);
    }

    /// <summary>What the dialog was left at, before a preset gets a name that only a deleted one had: it is not that one's, and its old text is not the new one's under "changed".</summary>
    /// <param name="before">The presets as they were.</param>
    public static CaptionDialogSetting Forget(this CaptionDialogSetting last, IReadOnlyList<CaptionPreset> before, CaptionPreset to)
    {
        ArgumentNullException.ThrowIfNull(last);
        ArgumentNullException.ThrowIfNull(to);
        if (Find(before, to.Name) is not null) return last;

        last = last.WithKeptFrom(to.Name, null);
        if (last.Preset is not { } name || !IsSame(name, to.Name) || to.Is(last)) return last;
        if (CaptionStyles.NameOf(last.Instruction) == CaptionStyles.Own) return last with { Preset = Deleted };

        // One of Studio's texts: the number and the words beside it were the deleted one's.
        var (limit, leaveOut) = PlainOf(last);
        return last with { Preset = null, MostWords = limit.For(CaptionAsk.Of(last.Instruction)).Words, LeaveOut = leaveOut, PlainMostWords = null, PlainIsTyped = null, PlainLeaveOut = null };
    }

    /// <summary>The same after a preset was deleted: the texts that are kept were made from none.</summary>
    public static CaptionDialogSetting WithoutOwnPreset(this CaptionDialogSetting last, string deleted)
    {
        ArgumentNullException.ThrowIfNull(last);
        return last.WithKeptFrom(deleted, null);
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
            : Studios.Concat([CaptionStyles.Own, Another]).Any(s => IsSame(s, name)) ? "One of Studio's own has that name. Choose another one."
            : presets.Any(p => IsSame(p.Name, name) && (renamed is null || !IsSame(p.Name, renamed))) ? "There is a preset of that name already. Choose another one."
            : Studios.Any(s => IsSame(Changed(s), name))
                || presets.Any(p => renamed is null || !IsSame(p.Name, renamed) ? IsSame(Changed(p.Name), name) || IsSame(p.Name, Changed(name)) : false) ? "The list says “…, changed” itself when a text was changed. Choose another name."
            : null;
    }

    private static IEnumerable<string> Studios => CaptionStyles.All.Select(s => s.Name).Append(Made);

    private static bool IsSame(string a, string b) => string.Equals(LookOf(a), LookOf(b), StringComparison.OrdinalIgnoreCase);

    // What one sees of it: two names nobody can tell apart are one.
    private static string LookOf(string name)
    {
        var seen = new string([.. Clean(name).Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control))]).Trim();
        return seen.IsNormalized() ? seen : seen.Normalize();
    }
}
