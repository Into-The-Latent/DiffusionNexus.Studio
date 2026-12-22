using DiffusionNexus.Studio.Core.Gallery;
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
/// <param name="IsVideo">The URL is a video's. Without a URL: a video the window cannot play.</param>
public sealed record ViewerPicture(string? Url, int? PlaceholderHue, bool IsVideo = false);

/// <summary>Has a caption: the viewer shows the editable caption panel.</summary>
public interface ICaptionedItem
{
    CaptionHistory Caption { get; }

    /// <summary>What became of the last change; null when there is nothing to say about it.</summary>
    CaptionNote? CaptionNote { get; }
}

/// <summary>Can be deleted: the viewer shows the button (and key Delete). It only asks; the page that opened it deletes.</summary>
public interface IDeletableItem;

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

/// <summary>
/// Can be a favorite: the viewer shows the star (and key S). It only asks (<see cref="ViewerSession.RequestFavorite"/>); the page that
/// opened it does it, and the star here is the page's answer.
/// </summary>
public interface IFavoriteItem
{
    bool Favorite { get; }
}

/// <summary>
/// Can be marked NSFW or safe: the viewer says what counts and shows the control. It only asks (<see cref="ViewerSession.RequestMark"/>);
/// the page that opened it marks, and the verdict here is the page's answer.
/// </summary>
public interface INsfwMarkItem
{
    /// <summary>Whether it is NSFW, and who says so.</summary>
    GalleryVerdict Verdict { get; }

    /// <summary>A sentence while Studio's library cannot be asked: then the verdict says nothing, and no mark can be saved. Null: it can.</summary>
    string? WhyNotKnown { get; }
}

/// <summary>Has content tags: the viewer shows them.</summary>
public interface IContentTagsItem
{
    /// <summary>Strongest first; null: not loaded yet.</summary>
    IReadOnlyList<GalleryTag>? Tags { get; }
}

public enum ViewerPlacement
{
    Docked,
    Undocked
}
