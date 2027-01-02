using System.Globalization;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.Enums;

namespace DiffusionNexus.Studio.Engine.Catalog;

/// <summary>What the catalog says belongs into the engine.</summary>
/// <param name="Configuration">The entry itself, for the SDK. A copy of the caller's own.</param>
/// <param name="WheelUrl">The llama.cpp package the entry chose.</param>
/// <param name="CatalogVersion">0 for a checkout that somebody named for a try.</param>
/// <param name="Sizes">The caption model's, from the smallest card to the largest.</param>
internal sealed record EngineEntry(
    InstallationConfiguration Configuration, string? WheelUrl, string? WheelName, int CatalogVersion, string CatalogCommit, IReadOnlyList<ModelSize> Sizes)
{
    /// <summary>For a line of the log.</summary>
    public string Catalog => NameOf(CatalogVersion, CatalogCommit);

    internal static string NameOf(int version, string commit) => version == 0 ? "a checkout of the catalog"
        : $"catalog v{version.ToString(CultureInfo.InvariantCulture)} ({commit[..Math.Min(7, commit.Length)]})";
}

/// <summary>The model's two files for cards from this many gigabytes on.</summary>
internal sealed record ModelSize(int CardGigabytes, Uri Model, Uri Projector)
{
    /// <summary>
    /// The entry has one download for the model and one for its projector, each with a link per size of card. A card's size without a link of its own takes
    /// the next smaller one's.
    /// </summary>
    internal static IReadOnlyList<ModelSize> Of(InstallationConfiguration configuration)
    {
        var links = configuration.ModelDownloads.Where(m => m.Enabled)
            .Select(m => m.DownloadLinks.Where(l => l.Enabled && Gigabytes(l.VramProfile) > 0).Select(l => (Card: Gigabytes(l.VramProfile), Link: new Uri(l.Url)))
                .OrderBy(l => l.Card).ToList())
            .Where(l => l.Count > 0)
            .ToList();
        var projector = links.FirstOrDefault(l => IsProjector(l[0].Link));
        var model = links.FirstOrDefault(l => !IsProjector(l[0].Link));
        if (model is null || projector is null) return [];

        return [.. model.Where(m => m.Card >= projector[0].Card).Select(m => new ModelSize(m.Card, m.Link, projector.Last(p => p.Card <= m.Card).Link))];
    }

    internal static bool IsProjector(Uri link) => link.Segments[^1].Contains("mmproj", StringComparison.OrdinalIgnoreCase);

    // VRAM_12GB
    private static int Gigabytes(VramProfile? profile) =>
        int.TryParse(profile?.ToString().Replace("VRAM_", "", StringComparison.Ordinal).Replace("GB", "", StringComparison.Ordinal), NumberStyles.None,
            CultureInfo.InvariantCulture, out var gigabytes) ? gigabytes : 0;
}
