using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>
/// One picture or video of the gallery, as the grid and the viewer share it (#74). One instance per path for as long as the file
/// is listed, also when the file changes: then <see cref="File"/> is another one. So it stays selected and open in the viewer.
/// </summary>
public sealed class GalleryItem(GalleryFile file, DatasetMediaKeys keys) : IViewerItem, INsfwMarkItem, IContentTagsItem
{
    /// <param name="Ratio">Null until some size was read. Of a changed file, the one before until its own is read.</param>
    private sealed record Known(GalleryFile File, double? Ratio, bool IsRead);

    // Replaced as one value, by the list's thread and the threads that read sizes; read by the page.
    private Known _known = new(file, null, false);
    private readonly Lock _reading = new();

    /// <summary>What Studio knows about the file (#75).</summary>
    /// <param name="Check">The tagger's rating, when it is about the file as it is now.</param>
    /// <param name="IsAsked">The user has just set the mark in the viewer, and it is not saved yet.</param>
    private sealed record Judged(GalleryCheck? Check, bool? Mark, bool IsAsked, GalleryVerdict Verdict, IReadOnlyList<GalleryTag>? Tags);

    // Replaced as one value too: by the session's threads, and by a click in the viewer, which may be another window's.
    private Judged _judged = new(null, null, false, GalleryNsfwRules.Judge(file.Media, null, null), null);

    /// <summary>The file as the last look found it. An unchanged file keeps the instance.</summary>
    public GalleryFile File => Volatile.Read(ref _known).File;

    /// <summary>The full path: one name may be in many folders.</summary>
    public string Key => File.Media.Path;

    public string Title => File.Media.Name;

    /// <summary>
    /// The picture's own proportions once <see cref="ReadSize"/> was called, else a square (a video: 16:9). Never reads the file
    /// itself: a render asks for it, for hundreds of tiles at once.
    /// </summary>
    public double AspectRatio => Volatile.Read(ref _known).Ratio ?? UnknownOf(File);

    /// <summary>
    /// <see cref="ReadSize"/> has read the file as it is, whether or not it is a picture that has one. Not true of a file that
    /// could not be read: whoever needs the size next asks again.
    /// </summary>
    public bool SizeKnown => Volatile.Read(ref _known).IsRead;

    /// <summary>A video the window cannot play has no address: the viewer says so.</summary>
    public ViewerPicture Picture => new(
        File.Media.IsVideo && !DatasetMediaEndpoint.IsPlayable(File.Media.Name) ? null : keys.Url(File.Media, MediaSize.Full), null, File.Media.IsVideo);

    /// <summary>Whether it is NSFW, and why. Not checked until the session judged it.</summary>
    public GalleryVerdict Verdict => Volatile.Read(ref _judged).Verdict;

    /// <summary>Set by the viewer. It counts at once and stays until the session has saved it, or could not.</summary>
    public bool? Mark
    {
        get => Volatile.Read(ref _judged).Mark;
        set => Replace((Item: this, Value: value), static (before, set) =>
            before with { Mark = set.Value, IsAsked = true, Verdict = GalleryNsfwRules.Judge(set.Item.File.Media, before.Check, set.Value) });
    }

    /// <summary>What the tagger saw, strongest first; empty for a file it never saw as it is now; null while that is not known.</summary>
    public IReadOnlyList<GalleryTag>? Tags => Volatile.Read(ref _judged).Tags;

    /// <summary>The rating <see cref="Tags"/> belong to; null when there is none for the file as it is now.</summary>
    internal GalleryCheck? Check => Volatile.Read(ref _judged).Check;

    /// <summary>Judges the file by what the library knows about it. True: something about it is different now.</summary>
    /// <param name="known">Null: the library cannot be asked.</param>
    internal bool Judge(GalleryKnowledge? known)
    {
        var media = File.Media;
        var check = known?.Checks.GetValueOrDefault(media.Path) is { } found && GalleryNsfwRules.Belongs(found, media) ? found : null;
        bool? saved = known is not null && known.Marks.TryGetValue(media.Path, out var isNsfw) ? isNsfw : null;
        return Replace((Media: media, Check: check, Saved: saved, IsKnown: known is not null), static (before, now) =>
        {
            // A read that began before the user's click was saved knows nothing of it.
            var mark = before.IsAsked ? before.Mark : now.Saved;
            var tags = !now.IsKnown ? null : now.Check is null ? [] : now.Check == before.Check ? before.Tags : null;
            return new Judged(now.Check, mark, before.IsAsked, GalleryNsfwRules.Judge(now.Media, now.Check, mark), tags);
        });
    }

    /// <summary>
    /// The mark the user set in the viewer was saved, or could not be: from now on the library's word counts. Not when he has
    /// clicked again meanwhile.
    /// </summary>
    internal void Settle(bool? mark) => Replace(mark, static (before, settled) =>
        before.IsAsked && before.Mark == settled ? before with { IsAsked = false } : before);

    /// <summary>Not when the file has another rating by now.</summary>
    internal void SetTags(GalleryCheck of, IReadOnlyList<GalleryTag> tags) => Replace((Of: of, Tags: tags), static (before, read) =>
        read.Of == before.Check ? before with { Tags = read.Tags } : before);

    private bool Replace<T>(T with, Func<Judged, T, Judged> change)
    {
        while (true)
        {
            var before = Volatile.Read(ref _judged);
            var after = change(before, with);
            if (after == before) return false;
            if (ReferenceEquals(Interlocked.CompareExchange(ref _judged, after, before), before)) return true;
        }
    }

    private static double UnknownOf(GalleryFile file) => file.Media.IsVideo ? 16.0 / 9 : 1;

    /// <summary>The file changed on the disk: its size is not known any more.</summary>
    internal void Change(GalleryFile file)
    {
        var before = Volatile.Read(ref _known);
        while (Interlocked.CompareExchange(ref _known, new Known(file, before.Ratio, false), before) is var now && !ReferenceEquals(now, before))
            before = now;
    }

    /// <summary>
    /// Reads the picture's size from its header; of a video, that of its preview picture. On the caller's thread. At most one read
    /// per file, however many callers ask at once: the others wait for it.
    /// </summary>
    /// <param name="sizeOf"><see cref="DatasetPreviews.ReadDimensions"/>.</param>
    internal void ReadSize(Func<DatasetMedia, PictureSize> sizeOf)
    {
        ArgumentNullException.ThrowIfNull(sizeOf);

        lock (_reading)
        {
            var known = Volatile.Read(ref _known);
            if (known.IsRead) return;

            var media = known.File.Media;
            var picture = !media.IsVideo ? media
                : media.VideoPreviewPath is { } preview ? media with { Path = preview, IsVideo = false, VideoPreviewPath = null }
                : null;
            var answer = picture is null ? new PictureSize(null, WasRead: true) : sizeOf(picture);
            if (!answer.WasRead) return;

            var ratio = answer.Size is { Width: > 0, Height: > 0 } size ? (double)size.Width / size.Height : UnknownOf(known.File);

            // Not when the file changed while it was read: its size is asked for again.
            Interlocked.CompareExchange(ref _known, new Known(known.File, ratio, true), known);
        }
    }
}
