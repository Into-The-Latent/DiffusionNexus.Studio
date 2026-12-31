namespace DiffusionNexus.Studio.Core.Library;

/// <summary>A LoRA the user has made himself, as the library stores it. No page on Civitai knows it.</summary>
/// <param name="Name">Another one of this name is its next version.</param>
/// <param name="VersionName">"Step 2,500".</param>
/// <param name="BaseModel">In Civitai's words; null: not known.</param>
/// <param name="Files">One, or the two of a model with high and low noise.</param>
/// <param name="IsNsfw">What it learned from is NSFW, so it is, and its picture too.</param>
public sealed record OwnLora(string Name, string VersionName, string? BaseModel, IReadOnlyList<string> TriggerWords, IReadOnlyList<OwnLoraFile> Files, OwnLoraPicture? Picture, bool IsNsfw);

/// <param name="Path">Where it lies now, in a LoRA folder.</param>
public sealed record OwnLoraFile(string Path, string Sha256, long SizeBytes)
{
    /// <summary>It was put there just now: whatever the library knows of this place was another file.</summary>
    public bool IsNew { get; init; }
}

/// <param name="Path">It is shown from there, so it has to stay.</param>
public sealed record OwnLoraPicture(string Path, int Width, int Height);
