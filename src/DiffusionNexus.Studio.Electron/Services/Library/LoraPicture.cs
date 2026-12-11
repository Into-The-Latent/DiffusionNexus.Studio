using System.Globalization;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Library;

/// <summary>
/// One preview picture of a LoRA version, as the detail panel's strip and the image viewer see it. Read-only: the viewer
/// shows its generation data and nothing to edit (no rating, favourite or caption). Equal by the picture's ID, so the
/// grid can key its tiles by it; the strip still builds each one once per version, because the viewer finds its
/// picture by reference.
/// </summary>
public sealed class LoraPicture : IViewerItem, IGenerationInfoItem, IEquatable<LoraPicture>
{
    public LoraPicture(LoraPictureDetail detail, string title)
    {
        ArgumentNullException.ThrowIfNull(detail);
        ArgumentNullException.ThrowIfNull(title);

        Id = detail.Id;
        Title = title;
        AspectRatio = detail.AspectRatio;
        IsNsfw = detail.IsNsfw;
        IsVideo = detail.IsVideo;
        Key = detail.Id.ToString(CultureInfo.InvariantCulture);
        _version = detail.Version;

        // The endpoint serves a video's poster for both sizes: playing video is not part of this slice.
        Picture = new ViewerPicture(LibraryImageUrls.Full(detail.Id, detail.Version), null);
        Info = new GenerationInfo(detail.Prompt ?? "", detail.NegativePrompt, detail.Model, [], detail.Seed, detail.Width, detail.Height);
    }

    // The picture's version token: its URLs name this picture for good (LibraryImageUrls).
    private readonly string _version;

    public int Id { get; }

    /// <summary>Whether SFW mode hides it, judged in its version's context.</summary>
    public bool IsNsfw { get; }

    public bool IsVideo { get; }

    /// <summary>The strip's thumbnail.</summary>
    public string ThumbnailUrl => LibraryImageUrls.Thumb(Id, _version);

    public string Key { get; }

    public string Title { get; }

    public double AspectRatio { get; }

    public ViewerPicture Picture { get; }

    public GenerationInfo Info { get; }

    public bool Equals(LoraPicture? other) => other is not null && Id == other.Id;

    public override bool Equals(object? obj) => Equals(obj as LoraPicture);

    public override int GetHashCode() => Id;
}
