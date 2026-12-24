using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>
/// One picture or video of the gallery, as the grid and the viewer share it (#74). One instance per path for as long as the file
/// is listed, also when the file changes: then <see cref="File"/> is another one. So it stays selected and open in the viewer.
/// </summary>
public sealed class GalleryItem(GalleryFile file, DatasetMediaKeys keys) : IViewerItem, IFavoriteItem, INsfwMarkItem, IContentTagsItem, IGenerationInfoItem, IBlurredItem, IDeletableItem
{
    /// <param name="Ratio">Null until some size was read. Of a changed file, the one before until its own is read.</param>
    /// <param name="Size">The picture's own, once it was read. A video has none: its preview picture's is not the video's.</param>
    /// <param name="IsStale">Somebody asked for the size, and it is not this file's: see <see cref="SizeIsStale"/>.</param>
    private sealed record Known(GalleryFile File, double? Ratio, bool IsRead, (int Width, int Height)? Size = null, bool IsStale = false);

    // Replaced as one value, by the list's thread and the threads that read sizes; read by the page.
    private Known _known = new(file, null, false);
    private readonly Lock _reading = new();
    private volatile bool _sizeAsked;

    /// <summary>What Studio knows about the file (#75).</summary>
    /// <param name="Check">The tagger's rating, when it counts for the file as it is now (<see cref="GalleryNsfwRules.Counts"/>).</param>
    private sealed record Judged(GalleryCheck? Check, GalleryVerdict Verdict, string? WhyNotKnown, IReadOnlyList<GalleryTag>? Tags);

    // Replaced as one value too, by the session alone.
    private Judged _judged = new(null, GalleryNsfwRules.Judge(file.Media, null, null), new GalleryKnowledgeState(GalleryKnowledgeStatus.NotRead).WhyNotKnown, null);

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

    /// <summary>
    /// Somebody asked for the size, and the file is another one since, or was another one than the listed when it was read (#89). Whoever
    /// asked does not ask again: the session reads it.
    /// </summary>
    internal bool SizeIsStale => Volatile.Read(ref _known).IsStale;

    /// <summary>A video the window cannot play has no address: the viewer says so.</summary>
    public ViewerPicture Picture => new(
        File.Media.IsVideo && !DatasetMediaEndpoint.IsPlayable(File.Media.Name) ? null : keys.Url(File.Media, MediaSize.Full), null, File.Media.IsVideo);

    /// <summary>Whether it is NSFW, and why. Not checked until the session judged it.</summary>
    public GalleryVerdict Verdict => Volatile.Read(ref _judged).Verdict;

    /// <summary>Null when the library was asked: without it the verdict only says what the user has just asked for, or nothing.</summary>
    public string? WhyNotKnown => Volatile.Read(ref _judged).WhyNotKnown;

    /// <summary>What the tagger saw, strongest first; empty for a file without a rating that counts; null while that is not known.</summary>
    public IReadOnlyList<GalleryTag>? Tags => Volatile.Read(ref _judged).Tags;

    /// <summary>The rating <see cref="Tags"/> belong to; null when none counts for the file as it is now.</summary>
    internal GalleryCheck? Check => Volatile.Read(ref _judged).Check;

    /// <summary>Judges the file. Only the session calls it, which knows the mark that counts. True: something about it is different now.</summary>
    /// <param name="known">Null: the library cannot be asked.</param>
    /// <param name="whyNotKnown">Why it cannot; null when it can.</param>
    /// <param name="mark">The user's mark that counts for the file; null: none.</param>
    internal bool Judge(GalleryKnowledge? known, string? whyNotKnown, bool? mark)
    {
        var media = File.Media;
        var check = known?.Checks.GetValueOrDefault(media.Path) is { } found && GalleryNsfwRules.Counts(found, media) ? found : null;
        return Replace((Check: check, Verdict: GalleryNsfwRules.Judge(media, check, mark), Why: whyNotKnown), static (before, now) =>
        {
            // That Studio has found out meanwhile whether the picture is still makes no other rating of it (#101): one that says NSFW counted before,
            // and keeps its tags.
            var rating = before.Check is { } was && now.Check == was with { IsStill = now.Check?.IsStill } ? was : now.Check;
            return new Judged(rating, now.Verdict, now.Why, now.Why is not null ? null : rating is null ? [] : rating == before.Check ? before.Tags : null);
        });
    }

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

    private volatile bool _favorite;

    /// <summary>It has a star (#77): the list's answer, set by the session with the view that shows it.</summary>
    public bool Favorite => _favorite;

    /// <summary>Only the session calls it. True: it is different now.</summary>
    internal bool SetFavorite(bool favorite)
    {
        if (_favorite == favorite) return false;

        _favorite = favorite;
        return true;
    }

    private volatile bool _blurred;

    /// <summary>
    /// SFW mode shows it blurred, because nobody has checked it (#89): the session's answer, set with the view it belongs to. It is
    /// shown, selected and counted as any other file; only how it is drawn is different.
    /// </summary>
    public bool IsBlurred => _blurred;

    /// <summary>Only the session calls it. True: it is different now.</summary>
    internal bool SetBlurred(bool blurred)
    {
        if (_blurred == blurred) return false;

        _blurred = blurred;
        return true;
    }

    private static double UnknownOf(GalleryFile file) => file.Media.IsVideo ? 16.0 / 9 : 1;

    /// <summary>The file changed on the disk: its size is not known any more.</summary>
    internal void Change(GalleryFile file)
    {
        var before = Volatile.Read(ref _known);
        while (Interlocked.CompareExchange(ref _known, new Known(file, before.Ratio, false, IsStale: _sizeAsked), before) is var now && !ReferenceEquals(now, before))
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

        _sizeAsked = true;
        lock (_reading)
        {
            var known = Volatile.Read(ref _known);
            if (!known.IsRead)
            {
                var media = known.File.Media;
                var picture = !media.IsVideo ? media
                    : media.VideoPreviewPath is { } preview ? media with { Path = preview, IsVideo = false, VideoPreviewPath = null }
                    : null;
                var answer = picture is null ? new PictureSize(null, WasRead: true) : sizeOf(picture);

                if (!answer.WasRead) return;

                // Nor the size of another file that has its name by now: the next look brings that one (#89).
                if (!DatasetMediaKeys.IsAsListed(media))
                {
                    Interlocked.CompareExchange(ref _known, known with { IsStale = true }, known);
                    return;
                }

                var ratio = answer.Size is { Width: > 0, Height: > 0 } size ? (double)size.Width / size.Height : UnknownOf(known.File);

                // Not when the file changed while it was read: its size is asked for again.
                Interlocked.CompareExchange(ref _known, new Known(known.File, ratio, true, media.IsVideo ? null : answer.Size), known);
            }
        }

        // Whichever of the two is read last puts them together. Also for a size that another call has just read: that one may not have
        // got here yet, and this caller draws what it finds.
        PutTogether();
    }

    /// <summary>How the file was made (#78).</summary>
    /// <param name="File">The file it was read from: of a file that changed since, it says nothing.</param>
    /// <param name="Info">What the viewer shows of it, with the size when that is known.</param>
    private sealed record Made(GalleryFile File, GenerationRead Read, GenerationInfo Info);

    private Made? _made;
    private int _madeReads;

    // The file whose fault came late and was told. Under the lock of the reads.
    private GalleryFile? _lateFaultOf;
    private readonly Lock _makingOut = new();
    private readonly Lock _puttingTogether = new();

    // Null as soon as the file changed.
    private Made? MadeNow => Volatile.Read(ref _made) is { } made && ReferenceEquals(made.File, File) ? made : null;

    /// <summary>How the picture was made; null until <see cref="ReadGeneration"/> has read the file as it is now.</summary>
    public GenerationInfo? Info => MadeNow?.Info;

    /// <summary>
    /// The file as it is was read, whatever was in it, or is still being read: of one that took too long the answer comes late
    /// (<see cref="TakeLate"/>). Not true of one that could not be read.
    /// </summary>
    internal bool GenerationKnown => MadeNow is { Read.State: not GenerationReadState.NotReadable };

    /// <summary>How often the file was read for it. Whoever has to wait for its turn notes the number before.</summary>
    internal int GenerationReads => Volatile.Read(ref _madeReads);

    /// <summary>
    /// Reads how the picture was made. Never its size: that read has no time limit, and may wait for a drive that does not answer. On the
    /// caller's thread. Callers that ask at once share one read. The same answer again keeps the instance, so a file that stays locked draws
    /// nothing however often it is asked for.
    /// </summary>
    /// <param name="read"><see cref="GenerationDataReader.Read(string, TimeSpan, Action{GenerationRead})"/>.</param>
    /// <param name="readsBefore"><see cref="GenerationReads"/> when it was asked for: an answer that came since is enough.</param>
    /// <param name="late">Gets the answer that came after the time was over, and the file it is of. For <see cref="TakeLate"/>.</param>
    /// <returns>
    /// Null; or the file as it is listed, when another one has its name by now (#89). Nothing of that one is taken: what is known of the
    /// listed file, that it is safe, is not true of it. A look at the folders brings it.
    /// </returns>
    internal GalleryFile? ReadGeneration(Func<string, Action<GenerationRead>, GenerationRead> read, int readsBefore, Action<GalleryFile, GenerationRead> late)
    {
        ArgumentNullException.ThrowIfNull(read);

        lock (_makingOut)
        {
            // Read while this call waited, or known since.
            if (GenerationKnown || (MadeNow is not null && readsBefore != _madeReads)) return null;

            // Of the file as it was before the read: one that changed meanwhile is read again.
            var file = File;
            var answer = read(file.Media.Path, answer => late(file, answer));
            if (IsOfAnother(file, answer)) return file;

            // It could not be read before, and takes too long this time (a server that is gone is looked for for 20 s): that is still the
            // reason. With another sentence in between, each late answer would be news, the page would ask again, and so on for ever.
            if (answer.State == GenerationReadState.TookTooLong && MadeNow is { Read: { State: GenerationReadState.NotReadable } fault })
                answer = fault with { State = GenerationReadState.TookTooLong };

            PutTogether(new Made(file, answer, null!));
            Volatile.Write(ref _madeReads, _madeReads + 1);
            return null;
        }
    }

    /// <summary>
    /// The answer holds what is in a file that is not the listed one. Asked after the read, so a file that was replaced in the middle of it
    /// counts too. One that could not be opened, or takes too long, gave nothing: why is said as ever.
    /// </summary>
    private static bool IsOfAnother(GalleryFile file, GenerationRead answer) =>
        !answer.IsFileFault && answer.State != GenerationReadState.TookTooLong && !DatasetMediaKeys.IsAsListed(file.Media);

    /// <summary>
    /// What a read that took too long gave after all. On that read's thread. It may be here before the answer that it takes too long, so it
    /// waits for that one. Nothing for a file that changed since: that one has a read of its own. Of a file that is another one than the
    /// listed nothing is taken either, and the sentence that it took too long goes too.
    /// </summary>
    /// <returns>
    /// <c>IsAnother</c>: the look has to be started that <see cref="ReadGeneration"/> asks for with its file. <c>IsNews</c>:
    /// whether the viewer has to hear of it: it shows something else now. Of a fault only the first time for this file: whoever hears of
    /// one asks again, and two reasons that take turns would keep the page reading for ever. The newest reason is there all the same, for
    /// the next look.
    /// </returns>
    internal (bool IsNews, bool IsAnother) TakeLate(GalleryFile file, GenerationRead answer)
    {
        // Before the lock: it asks the disk.
        var isAnother = IsOfAnother(file, answer);

        lock (_makingOut)
        {
            if (MadeNow is not { Read.State: GenerationReadState.TookTooLong } before || !ReferenceEquals(before.File, file)) return (false, false);

            if (isAnother)
            {
                lock (_puttingTogether) Volatile.Write(ref _made, null);
                return (false, true);
            }

            PutTogether(new Made(file, answer, null!));
            if (answer.State == GenerationReadState.NotReadable)
            {
                if (ReferenceEquals(_lateFaultOf, file)) return (false, false);
                _lateFaultOf = file;
            }

            return (!ReferenceEquals(Info, before.Info), false);
        }
    }

    /// <summary>The size and how it was made are read apart, by whoever comes first.</summary>
    /// <param name="read">A new answer; null: there is a new size.</param>
    private void PutTogether(Made? read = null)
    {
        lock (_puttingTogether)
        {
            var known = Volatile.Read(ref _known);
            if ((read ?? _made) is not { } made) return;

            var info = GalleryGeneration.InfoOf(made.Read, ReferenceEquals(made.File, known.File) ? known.Size : null);
            if (_made is { } last && last.Info.SaysTheSameAs(info)) info = last.Info;
            if (read is not null || !ReferenceEquals(info, made.Info)) Volatile.Write(ref _made, made with { Info = info });
        }
    }
}
