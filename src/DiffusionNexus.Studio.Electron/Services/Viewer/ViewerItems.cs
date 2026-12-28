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

    /// <summary>What the engine does with it; null: nothing.</summary>
    CaptionMark? CaptionMark => null;

    /// <summary>The cursor is in its box: until this is disposed, nobody else writes its caption. Null: nobody would.</summary>
    IDisposable? StartTyping() => null;
}

/// <summary>Can be deleted: the viewer shows the button (and key Delete). It only asks; the page that opened it deletes.</summary>
public interface IDeletableItem;

/// <summary>Has generation data: the viewer shows how the picture was made.</summary>
public interface IGenerationInfoItem
{
    /// <summary>Null: not read yet, and the panel is not drawn.</summary>
    GenerationInfo? Info { get; }
}

/// <param name="Weights">Ready for the screen ("0.80", "0.80, 0.50" for one that is loaded twice); null when none was read.</param>
public sealed record GenerationLora(string Name, string? Weights);

/// <summary>How a picture was made. The panel shows a row only for what is there: a value that was not read is null, and a blank text is none.</summary>
/// <param name="Note">A sentence in place of all the rows: why there is nothing to show.</param>
public sealed record GenerationInfo(
    string Prompt,
    string? NegativePrompt,
    string? Model,
    IReadOnlyList<GenerationLora> Loras,
    long? Seed,
    int? Width,
    int? Height,
    string? Sampler = null,
    string? Scheduler = null,
    int? Steps = null,
    double? Cfg = null,
    double? Guidance = null,
    double? Denoise = null,
    string? Note = null)
{
    /// <summary>Whether there is anything to show.</summary>
    public bool IsEmpty =>
        new[] { Prompt, NegativePrompt, Model, Sampler, Scheduler, Note }.All(string.IsNullOrWhiteSpace) && Loras.Count == 0 && !ShowsDenoise
        && Seed is null && Steps is null && !IsNumber(Cfg) && !IsNumber(Guidance) && (Width is null || Height is null);

    /// <summary>Only a picture that was made from another one has a denoise worth a row.</summary>
    public bool ShowsDenoise => IsNumber(Denoise) && Denoise < 1;

    /// <summary>A file may say "NaN" or a number past all others: that is no value.</summary>
    public static bool IsNumber(double? value) => value is { } number && double.IsFinite(number);

    /// <summary>The LoRAs compared one by one: the record itself compares the lists by reference.</summary>
    public bool SaysTheSameAs(GenerationInfo? other) =>
        other is not null && this with { Loras = other.Loras } == other && Loras.SequenceEqual(other.Loras);
}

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

/// <summary>
/// May be drawn blurred (#89): the viewer then says why, shows nothing of how it was made, plays and zooms nothing, and has a button that
/// asks to show it (<see cref="ViewerSession.RequestUnblur"/>). The page that opened the viewer decides, and the flag is its answer.
/// </summary>
public interface IBlurredItem
{
    bool IsBlurred { get; }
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
