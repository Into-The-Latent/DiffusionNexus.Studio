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

        // It may have got another name since.
        return Find(presets, setting.Preset) ?? (CaptionStyles.NameOf(setting.Instruction) == CaptionStyles.Own ? presets.FirstOrDefault(p => p.Is(setting)) : null);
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

    /// <summary>The next setting, which still knows the last text of the user's own: that of <paramref name="last"/>, or the one it knew.</summary>
    public static CaptionDialogSetting After(this CaptionDialogSetting next, CaptionDialogSetting last, IReadOnlyList<CaptionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(last);
        return IsOwn(last, presets)
            ? next with { Own = last.Instruction, OwnMostWords = last.MostWords, OwnLeaveOut = last.LeaveOut, OwnPreset = OriginOf(last, presets)?.Name }
            : next with { Own = last.Own, OwnMostWords = last.OwnMostWords, OwnLeaveOut = last.OwnLeaveOut, OwnPreset = last.OwnPreset };
    }

    /// <summary>Why a preset cannot have that name; null: it can.</summary>
    /// <param name="renamed">The one that gets it; null: a new one.</param>
    public static string? WhyNotName(string name, IReadOnlyList<CaptionPreset> presets, string? renamed = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(presets);
        name = name.Trim();
        return name.Length == 0 ? "Give it a name."
            : name.Length > MostName ? $"A name has {MostName} characters at most."
            : CaptionStyles.All.Any(s => IsSame(s.Name, name)) || IsSame(name, CaptionStyles.Own) || IsSame(name, Made) ? "One of Studio's own has that name. Choose another one."
            : presets.Any(p => IsSame(p.Name, name) && (renamed is null || !IsSame(p.Name, renamed))) ? "There is a preset of that name already. Choose another one."
            : null;
    }

    private static bool IsSame(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
