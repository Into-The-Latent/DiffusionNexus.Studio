namespace DiffusionNexus.Studio.Downloads;

/// <summary>What a <see cref="TargetChoice"/> says about the folder.</summary>
public enum TargetRule
{
    /// <summary>The settings decide: their folder, and for a LoRA their two subfolder ticks.</summary>
    AsSet,

    /// <summary>The folder as it is: nothing is added below it.</summary>
    Exactly,

    /// <summary>Below a folder: for a LoRA the choice's own two ticks, for a model its kind's subfolder.</summary>
    Below,
}

/// <summary>
/// Where a download goes, as one value (#71): as the settings say, exactly into a folder, or below one with the subfolders
/// named here. Two choices that say the same are equal.
/// </summary>
public sealed record TargetChoice
{
    private TargetChoice(TargetRule rule, string? folder, bool byBaseModel, bool byCategory)
    {
        Rule = rule;
        Folder = folder;
        ByBaseModel = byBaseModel;
        ByCategory = byCategory;
    }

    /// <summary>
    /// As the settings have it: a LoRA in the LoRA folder for downloads with the settings' two ticks, a model in its kind's
    /// subfolder of the model folder.
    /// </summary>
    public static TargetChoice AsSet { get; } = new(TargetRule.AsSet, null, false, false);

    /// <summary>Into <paramref name="folder"/> itself, a LoRA and a model alike. A blank folder is an <see cref="ArgumentException"/>.</summary>
    public static TargetChoice Exactly(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return new(TargetRule.Exactly, folder, false, false);
    }

    /// <summary>
    /// Below <paramref name="folder"/>, or below the folder the settings name when it is null or blank: a LoRA in the
    /// subfolders the two ticks name (whatever the settings' ticks are), a model in its kind's subfolder (the ticks are
    /// ignored for it).
    /// </summary>
    public static TargetChoice Below(string? folder, bool byBaseModel, bool byCategory) =>
        new(TargetRule.Below, string.IsNullOrWhiteSpace(folder) ? null : folder, byBaseModel, byCategory);

    public TargetRule Rule { get; }

    /// <summary>The folder; null for <see cref="TargetRule.AsSet"/>, and for <see cref="TargetRule.Below"/> "the folder the settings name".</summary>
    public string? Folder { get; }

    /// <summary>For a LoRA: a subfolder named after its base model. False unless <see cref="TargetRule.Below"/>.</summary>
    public bool ByBaseModel { get; }

    /// <summary>For a LoRA: a subfolder named after its category. False unless <see cref="TargetRule.Below"/>.</summary>
    public bool ByCategory { get; }
}
