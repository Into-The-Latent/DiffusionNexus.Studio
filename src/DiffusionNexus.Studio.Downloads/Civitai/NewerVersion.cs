namespace DiffusionNexus.Studio.Downloads.Civitai;

/// <summary>
/// Which version of a Civitai page the LoRA Viewer announces as newer (#45). "Newer" is Civitai's own order
/// (<see cref="ModelOffer.Versions"/>, newest first) within one base model: a version for another base model is no update
/// of the one the user has, and a page often carries one version per base model.
/// </summary>
public static class NewerVersion
{
    /// <summary>
    /// The version to announce; null when there is none. Walking newest first, the first version that is
    /// <see cref="OfferState.Free"/> or <see cref="OfferState.InQueue"/>, whose base model equals (case ignored) that of an
    /// <see cref="OfferState.Installed"/> version further down, with no installed version of that base model above it. A
    /// base model whose installed version Civitai no longer lists announces nothing: without it, "newer" cannot be known.
    /// Early-access and paid versions are never announced, and a version without a base model never matches.
    /// </summary>
    public static VersionOffer? Of(ModelOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);

        var versions = offer.Versions;
        for (var i = 0; i < versions.Count; i++)
        {
            var version = versions[i];
            if (version.State is not (OfferState.Free or OfferState.InQueue) || string.IsNullOrWhiteSpace(version.BaseModel))
                continue;

            if (versions.Take(i).Any(v => IsInstalledOf(v, version.BaseModel)))
                continue;

            if (versions.Skip(i + 1).Any(v => IsInstalledOf(v, version.BaseModel)))
                return version;
        }

        return null;
    }

    private static bool IsInstalledOf(VersionOffer version, string baseModel) =>
        version.State == OfferState.Installed && string.Equals(version.BaseModel, baseModel, StringComparison.OrdinalIgnoreCase);
}
