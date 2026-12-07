using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>
/// A picture the image viewer can show. The viewer works from data only (an undocked viewer is another
/// Blazor session and can't use a module's markup); what a picture can do decides which panels and
/// tools appear, through the optional interfaces below, never which module opened it.
/// </summary>
public interface IViewerItem
{
    /// <summary>Stable within its list.</summary>
    string Key { get; }

    /// <summary>The file name.</summary>
    string Title { get; }

    /// <summary>Width / height.</summary>
    double AspectRatio { get; }

    ViewerPicture Picture { get; }
}

/// <summary>Where the pixels come from: a URL, or (the mockups) a placeholder colour.</summary>
public sealed record ViewerPicture(string? Url, int? PlaceholderHue);

/// <summary>Has a caption: the viewer shows the editable caption panel.</summary>
public interface ICaptionedItem
{
    string Caption { get; set; }
}

/// <summary>Has generation data: the viewer shows prompt, model, LoRAs, seed and size.</summary>
public interface IGenerationInfoItem
{
    GenerationInfo Info { get; }
}

public sealed record GenerationInfo(
    string Prompt,
    string? NegativePrompt,
    string? Model,
    IReadOnlyList<string> Loras,
    long? Seed,
    int? Width,
    int? Height);

/// <summary>Can be rated Ready / Trash: the viewer shows the rating bar (and keys 1/2/3).</summary>
public interface IRateableItem
{
    ImageRating Rating { get; set; }
}

/// <summary>Can be a favourite: the viewer shows the star (and key S).</summary>
public interface IFavoriteItem
{
    bool Favorite { get; set; }
}

public enum ViewerPlacement
{
    Docked,
    Undocked
}
