using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Comparing;

/// <summary>
/// The Image Comparer in one window (#113, scoped): its two sources, the pairs in them, what is on the stage, and what SFW mode leaves of all
/// that. It lives as long as the window, so leaving the page and coming back finds everything as it was. It reads files and changes none.
/// <para>
/// Commands come on the window's thread. Files are read off it, and everything is worked out under one lock and replaced as one value.
/// </para>
/// </summary>
public sealed class ComparerSession(
    IDatasetList datasets, IStudioSettingsStore settings, IGalleryMarks marks, IStudioDatabase database, IContentModeService modes,
    ILogger<ComparerSession> logger) : IDisposable
{
    private static readonly GalleryKnowledgeState NotAsked = new(GalleryKnowledgeStatus.NotRead);

    /// <summary>What is open on a side. Both sides hold the same one when they show the same place.</summary>
    /// <param name="Folder">Where a dataset's version or a folder is; null for pictures that were dropped or sent.</param>
    /// <param name="IsUnread">It could not be read at the last look: the pictures are those of the look before.</param>
    /// <param name="Beside">What was sent or dropped beside the pictures: no later look finds it.</param>
    private sealed record Side(ComparerSource Source, string? Folder, ComparerRead Read, bool IsUnread = false, LeftOut Beside = default)
    {
        public int Videos => Read.Videos + Beside.Videos;

        public int NotRead => Read.NotRead.Count + Beside.NotRead;

        public bool IsPlaceOf(Side other) =>
            Source == other.Source || (Folder is not null && string.Equals(Folder, other.Folder, StringComparison.OrdinalIgnoreCase));
    }

    private readonly record struct LeftOut(int Videos, int NotRead);

    /// <summary>What is being read for a side.</summary>
    /// <param name="IsOwn">The user chose it for this side. Else it is the first choice of an empty comparer, made for the other one.</param>
    private readonly record struct Choice(int Number, bool IsOwn);

    /// <summary>Everything the content mode decides, before the search and the stage.</summary>
    private sealed record Judged(
        ContentMode Mode, ComparerOpened? Before, ComparerOpened? After, IReadOnlyList<ComparerPair> Pairs, IReadOnlyList<int> Places,
        IReadOnlyList<ComparerPicture> BeforePictures, IReadOnlyList<ComparerPicture> AfterPictures,
        int Unpaired, int Pictures, int HiddenPairs, int HiddenPictures, int BlurredPairs, int BlurredPictures, int NotAnswered);

    private readonly Lock _gate = new();

    // ---------- under the lock ----------

    private Side? _before;
    private Side? _after;

    // The user swapped since the sources were chosen: a result is Before.
    private bool _isTurned;

    // The pairs the user made, until a source is another one. As they are without a swap: the result is After.
    private List<ComparerPlace> _kept = [];

    private ComparerSet _set = ComparerSet.Empty;
    private Judged? _judged;
    private ComparerState? _state;

    // What is on the stage, also while SFW mode hides it; the way back to NSFW finds it. ByUser: he put the two there himself.
    private (ComparerPlace Place, bool ByUser) _at;
    private ComparerPlace _lastPair;

    // Null: "All pictures" is open while there is no pair.
    private bool _wantsAll;
    private string _search = "";
    private string? _notice;

    // The last choice of each side, until it is there; the answer of an older one is dropped. A choice for one side takes nothing from the other's.
    private int _choices;
    private Choice? _beforeChoice;
    private Choice? _afterChoice;

    private IReadOnlyList<Dataset> _datasets = [];
    private ComparerJudge _judge = new([]);

    // What the user chose to see in SFW mode though nobody has checked it: this window's, never saved. A file that changed is another one.
    private readonly HashSet<DatasetMedia> _unblurred = [];

    private GalleryKnowledge? _known;
    private GalleryKnowledgeState _knowledge = NotAsked;

    // One question at a time, and at most one after it. A new number with every visit of the page: what was asked before says nothing.
    private int _visit;
    private bool _isShown;
    private bool _asking;
    private bool _askAgain;
    private bool _disposed;

    // ---------- the window's thread ----------

    private bool _settingsRead;
    private bool _layoutChosen;
    private bool _barChosen;
    private readonly SavedChoice _layoutSave = new();
    private readonly SavedChoice _barSave = new();

    private readonly CancellationTokenSource _life = new();

    /// <summary>How a folder is read. Tests count the reads, or hold them.</summary>
    internal Func<string, ComparerRead> ReadFolder { get; set; } = ComparerFolder.Read;

    /// <summary>The wait before a failed read of the library is tried again. Tests replace it so they never sleep.</summary>
    internal Func<TimeSpan, CancellationToken, Task> RetryWait { get; set; } = Task.Delay;

    /// <summary>Something the page shows changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>What the page shows, always of the content mode as it is now.</summary>
    public ComparerState State
    {
        get
        {
            if (Volatile.Read(ref _state) is { } state && state.Mode == modes.Mode) return state;

            lock (_gate) return Compose();
        }
    }

    public CompareLayout Layout { get; private set; }

    /// <summary>What the bar of pictures below the stage does. Only the user changes it.</summary>
    public CompareBar Bar { get; private set; }

    /// <summary>Why the layout or the bar that was chosen could not be saved; null when both were.</summary>
    public string? LayoutProblem => _layoutSave.Problem ?? _barSave.Problem;

    /// <summary>How large the pictures are before anybody zooms: this window's, never saved.</summary>
    public CompareFit Fit { get; set; }

    // ---------- the page comes and goes ----------

    /// <summary>The page is there: the library is asked, and what is open is looked at again.</summary>
    public async Task ShowAsync()
    {
        lock (_gate)
        {
            if (_disposed || _isShown) return;

            _isShown = true;
            _visit++;
            _knowledge = GalleryKnowledgeReader.WithoutAnAnswer(database);
            TakeDatasets();
            Judge();
        }

        datasets.Changed += OnDatasetsChanged;
        marks.Changed += AskTheLibrary;
        database.Changed += AskTheLibrary;
        AskTheLibrary();

        if (!_settingsRead) await ReadSettingsAsync();
        await RefreshAsync();
    }

    /// <summary>
    /// The page is gone. What is open stays. What the library said is forgotten: nobody tells of a mark that is made meanwhile in the Gallery, and
    /// it has to count from the first moment on the way back.
    /// </summary>
    public void Hide()
    {
        datasets.Changed -= OnDatasetsChanged;
        marks.Changed -= AskTheLibrary;
        database.Changed -= AskTheLibrary;
        lock (_gate)
        {
            if (!_isShown) return;

            _isShown = false;
            _visit++;
            (_knowledge, _known) = (NotAsked, null);
            (_asking, _askAgain) = (false, false);
            _notice = null;
            Judge();
        }
    }

    private async Task ReadSettingsAsync()
    {
        _settingsRead = true;
        try
        {
            var saved = (await settings.LoadAsync()).Settings;
            var layout = _layoutChosen ? Layout : saved.ComparerView;
            var bar = _barChosen ? Bar : saved.ComparerBar;
            if ((layout, bar) == (Layout, Bar)) return;

            (Layout, Bar) = (layout, bar);
            Raise();
        }
        catch (Exception)
        {
            // The slider, and the bar shown. What is wrong with the settings is said where they are shown.
        }
    }

    public async Task SetLayoutAsync(CompareLayout layout)
    {
        _layoutChosen = true;
        if (Layout == layout) return;

        Layout = layout;
        await SaveAsync(_layoutSave, settings.SaveComparerViewAsync(layout, CancellationToken.None));
    }

    /// <summary>Shows the bar of pictures below the stage, hides it, or lets it hide itself. What is on the stage stays, and the arrows go through the same pairs.</summary>
    public async Task SetBarAsync(CompareBar bar)
    {
        _barChosen = true;
        if (Bar == bar) return;

        Bar = bar;
        await SaveAsync(_barSave, settings.SaveComparerBarAsync(bar, CancellationToken.None));
    }

    private async Task SaveAsync(SavedChoice choice, Task saving)
    {
        var save = ++choice.Saves;
        string? problem = null;
        try
        {
            await saving;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = $"The view could not be saved: {ex.Message}";
        }

        // The last choice is the one that counts.
        if (save != choice.Saves || problem == choice.Problem) return;

        choice.Problem = problem;
        Raise();
    }

    // The layout and the bar are two settings: one that was saved says nothing about the other.
    private sealed class SavedChoice
    {
        public int Saves { get; set; }

        public string? Problem { get; set; }
    }

    // ---------- the sources ----------

    /// <summary>
    /// A version of a dataset for one side; the newest one with pictures without a number. The first choice fills both sides: After is the newest version,
    /// Before the one it was made from.
    /// </summary>
    public Task ChooseDatasetAsync(ComparerSide side, string dataset, int? version = null)
    {
        ArgumentNullException.ThrowIfNull(dataset);

        return ChooseAsync(side, isFirst =>
        {
            var versions = datasets.Current.Datasets?.FirstOrDefault(d => string.Equals(d.Name, dataset, StringComparison.OrdinalIgnoreCase)) is { } found
                ? found.Versions
                : [];
            if (version is { } number)
            {
                if (versions.FirstOrDefault(v => v.Number == number) is not { } chosen) return new Found(ComparerWords.VersionNotReadText);

                return new Found(Read(chosen));
            }

            var offered = versions.Where(v => v.Pictures > 0 && ContentRules.IsVisible(v.IsNsfw, modes.Mode)).ToList();
            if (offered.Count == 0) return new Found(ComparerWords.NothingInDatasetText);

            var newest = offered[^1];
            if (!isFirst) return new Found(Read(newest));

            var original = offered.FirstOrDefault(v => v.Number == newest.MadeFrom && v != newest) ?? offered.LastOrDefault(v => v != newest);
            var after = Read(newest);
            return new Found(original is null ? after : Read(original), after);
        }, dataset);

        Side Read(DatasetVersion version) => new(new DatasetSource(dataset, version.Number), version.Folder, ReadOrSay(version.Folder,
            ComparerWords.NothingInVersionText, ComparerWords.VersionNotReadText));
    }

    /// <summary>The pictures directly in a folder. The first choice fills both sides with it.</summary>
    public Task ChooseFolderAsync(ComparerSide side, string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return ChooseAsync(side, _ => Folder(folder), folder);
    }

    /// <summary>
    /// What was dropped from Explorer. On an empty comparer it is as if it was sent: one set in which pairs are looked for, or one picture whose partner is;
    /// else it is the source of that side.
    /// </summary>
    public Task DropAsync(ComparerSide side, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) return Task.CompletedTask;

        return ChooseAsync(side, isFirst =>
        {
            if (paths is [var only] && Directory.Exists(only)) return Folder(only);

            var read = ReadPaths(paths);
            if (read.Pictures.Count == 0) return new Found(ComparerWords.NothingDroppedText);

            return isFirst && read.Pictures.Count == 1
                ? WithPartner(read.Pictures[0], new LeftOut(read.Videos, read.NotRead.Count))
                : new Found(new Side(new PicturesSource(paths), null, read));
        }, LogText.List(paths));
    }

    /// <summary>
    /// Pictures from the Gallery, a dataset or the viewer. They replace what was open. Several are one set in which pairs are looked for. For a single one
    /// Studio looks for its partner; when there is none it is Before, and the next single one that is sent becomes After.
    /// </summary>
    /// <param name="videos">How many videos were among them: they are left out and counted.</param>
    public Task SendAsync(IReadOnlyList<SentPicture> pictures, int videos)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        if (pictures.Count == 0 && videos == 0) return Task.CompletedTask;

        string[] paths = [.. pictures.Select(p => p.Media.Path)];
        return ChooseAsync(side: null, _ =>
        {
            if (paths.Length == 0) return new Found(ComparerWords.OnlyPicturesText);

            var read = ReadPaths(paths);
            if (read.Pictures.Count == 0) return new Found(ComparerWords.SentAreGoneText);

            // What he chose to see in the Gallery is not blurred again.
            lock (_gate) _unblurred.UnionWith(pictures.Where(p => p.IsUnblurred).Select(p => p.Media));

            var sent = new Side(new PicturesSource(paths), null, read, Beside: new LeftOut(videos, 0));
            if (read.Pictures.Count > 1) return new Found(sent) { IsNew = true };

            return Waiting() is var (waiting, isBefore) && !PicturePairs.IsSame(read.Pictures[0], waiting.Read.Pictures[0])
                ? (isBefore ? new Found(waiting, sent) : new Found(sent, waiting)) with { IsNew = true }
                : WithPartner(read.Pictures[0], new LeftOut(videos, read.NotRead.Count));
        }, LogText.List(paths));
    }

    /// <summary>What was dropped or sent. The page counts what is not there any more; which files these are says the Console.</summary>
    private ComparerRead ReadPaths(IReadOnlyList<string> paths)
    {
        var read = ComparerFolder.ReadPaths(paths);
        SayWhatIsNotRead(read);
        return read;
    }

    private void SayWhatIsNotRead(ComparerRead read)
    {
        if (ComparerWords.NotReadText(read.NotRead.Count) is { } text) logger.Warning($"Image Comparer: {text}", LogText.List(read.NotRead));
    }

    /// <summary>The one picture that waits for another, and on which side; null when anything else is open.</summary>
    private (Side Side, bool IsBefore)? Waiting()
    {
        lock (_gate)
        {
            return (_before is null) != (_after is null) && (_before ?? _after) is { Source: PicturesSource, Read.Pictures.Count: 1 } side
                ? (side, _before is not null)
                : null;
        }
    }

    /// <summary>
    /// One picture and what it belongs to: in a dataset the version its own was made from, else the one before, else the one after; then its own folder. Both
    /// versions are open then, so that the user can go on from there.
    /// </summary>
    private Found WithPartner(DatasetMedia picture, LeftOut beside)
    {
        var alone = new Side(new PicturesSource([picture.Path]), null, new ComparerRead([picture], 0), Beside: beside);
        if (VersionOf(picture) is var (dataset, own))
        {
            var shown = dataset.Versions.Where(v => v != own && ContentRules.IsVisible(v.IsNsfw, modes.Mode)).ToList();
            DatasetVersion?[] others =
                [shown.Find(v => v.Number == own.MadeFrom), shown.FindLast(v => v.Number < own.Number), shown.Find(v => v.Number > own.Number)];
            foreach (var other in others.OfType<DatasetVersion>().Distinct())
            {
                if (Open(dataset, own) is not { } mine) break;
                if (Open(dataset, other) is not { } theirs) continue;

                var isBefore = other.Number == own.MadeFrom || other.Number < own.Number;
                var (before, after) = isBefore ? (theirs, mine) : (mine, theirs);
                if (PairOf(picture, PicturePairs.Between(before.Read.Pictures, after.Read.Pictures).Pairs) is { } pair)
                {
                    return new Found(before with { Beside = beside }, after)
                    {
                        IsNew = true, Stage = new ComparerPlace(pair.Before, pair.After), Own = mine with { Beside = beside }
                    };
                }
            }
        }

        var folder = Path.GetDirectoryName(picture.Path);
        if (folder is not null && TryRead(folder) is { } around)
        {
            var pairs = PicturePairs.Within(around.Pictures).Pairs.Where(p => PicturePairs.IsSame(p.Before, picture) || PicturePairs.IsSame(p.After, picture)).ToList();
            if (PairOf(picture, pairs) is { } pair)
            {
                string[] paths = [.. pairs.SelectMany(p => (string[])[p.Before.Path, p.After.Path]).Distinct(StringComparer.OrdinalIgnoreCase)];
                var family = new Side(new PicturesSource(paths), null, ComparerFolder.ReadPaths(paths), Beside: beside);
                return new Found(family) { IsNew = true, Stage = new ComparerPlace(pair.Before, pair.After), Own = alone };
            }
        }

        return new Found(alone, null) { IsNew = true };

        Side? Open(Dataset dataset, DatasetVersion version) =>
            TryRead(version.Folder) is { } read ? new Side(new DatasetSource(dataset.Name, version.Number), version.Folder, read) : null;

        // The picture as the result of another one first: that is what it was made for.
        static PicturePair? PairOf(DatasetMedia picture, IReadOnlyList<PicturePair> pairs) =>
            pairs.FirstOrDefault(p => PicturePairs.IsSame(p.After, picture)) ?? pairs.FirstOrDefault(p => PicturePairs.IsSame(p.Before, picture));
    }

    private (Dataset Dataset, DatasetVersion Version)? VersionOf(DatasetMedia picture)
    {
        var folder = Path.GetDirectoryName(picture.Path);
        foreach (var dataset in datasets.Current.Datasets ?? [])
        {
            foreach (var version in dataset.Versions)
            {
                if (string.Equals(version.Folder, folder, StringComparison.OrdinalIgnoreCase)) return (dataset, version);
            }
        }

        return null;
    }

    /// <summary>A place where a partner may be; null when it cannot be read: it is looked for elsewhere.</summary>
    private ComparerRead? TryRead(string folder)
    {
        try
        {
            return ReadFolder(folder);
        }
        catch (Exception ex)
        {
            logger.Warning("Image Comparer: a folder could not be read", folder, ex);
            return null;
        }
    }

    private Found Folder(string folder) => new(new Side(new FolderSource(folder), Path.TrimEndingDirectorySeparator(folder),
        ReadOrSay(folder, ComparerWords.NothingInFolderText, ComparerWords.FolderNotReadText)));

    /// <summary>What a choice found for the sides it was made for, or why there is nothing.</summary>
    private sealed record Found(Side? Before, Side? After, string? Notice = null)
    {
        public Found(string notice) : this(null, null, notice)
        {
        }

        /// <summary>The same place for whichever side it is for, or for both.</summary>
        public Found(Side one) : this(one, one)
        {
        }

        /// <summary>What the user gave, when the other one is a partner that was looked for: it is what a single side gets.</summary>
        public Side? Own { get; init; }

        /// <summary>It is a new start: nothing of what was on the stage stays there.</summary>
        public bool IsNew { get; init; }

        /// <summary>What comes on the stage of a new start; the first pair when it is empty.</summary>
        public ComparerPlace Stage { get; init; }
    }

    /// <summary>There is nothing to open, and the page says why.</summary>
    private sealed class NothingFoundException(string notice, Exception? inner = null) : Exception(notice, inner);

    private ComparerRead ReadOrSay(string folder, string nothingText, string notReadText)
    {
        ComparerRead read;
        try
        {
            read = ReadFolder(folder);
        }
        catch (Exception ex)
        {
            throw new NothingFoundException(notReadText, ex);
        }

        return read.Pictures.Count == 0 ? throw new NothingFoundException(nothingText) : read;
    }

    /// <summary>
    /// Reads what was chosen, off the window's thread. Another choice for the same side meanwhile, or Clear, and what was found is dropped; one for the
    /// other side leaves it.
    /// </summary>
    /// <param name="side">Null: it is for both, whatever is open or being read.</param>
    /// <param name="find">Gets whether this is the first choice of an empty comparer: that one is for both sides, until the user chooses for the other.</param>
    private async Task ChooseAsync(ComparerSide? side, Func<bool, Found> find, string? detail)
    {
        int number;
        bool isFirst;
        lock (_gate)
        {
            if (_disposed) return;

            number = ++_choices;
            var other = side switch
            {
                ComparerSide.Before => _afterChoice,
                ComparerSide.After => _beforeChoice,
                _ => null
            };
            isFirst = _before is null && _after is null && other is not { IsOwn: true };
            if (side != ComparerSide.After || isFirst) _beforeChoice = new Choice(number, side != ComparerSide.After);
            if (side != ComparerSide.Before || isFirst) _afterChoice = new Choice(number, side != ComparerSide.Before);
            _notice = null;
            Compose();
        }

        Raise();

        // Which folders are NSFW is known before anything of a folder is shown.
        if (!datasets.Current.IsKnown) await datasets.RefreshAsync();

        await Task.Run(() =>
        {
            Found found;
            try
            {
                found = find(isFirst);
            }
            catch (NothingFoundException ex)
            {
                found = new Found(ex.Message);
                if (ex.InnerException is { } error) logger.Warning("Image Comparer: a folder could not be read", detail, error);
            }

            lock (_gate)
            {
                var (isForBefore, isForAfter) = (_beforeChoice?.Number == number, _afterChoice?.Number == number);
                if (_disposed || (!isForBefore && !isForAfter)) return;

                if (TakeDatasets()) Judge();
                if (isForBefore) _beforeChoice = null;
                if (isForAfter) _afterChoice = null;
                if (found.Notice is { } notice)
                {
                    _notice = notice;
                    Compose();
                }
                else
                {
                    Open(found, isForBefore, isForAfter);
                }
            }

            Raise();
        });
    }

    /// <summary>Under the lock.</summary>
    private void Open(Found found, bool isForBefore, bool isForAfter)
    {
        // For one side alone it is what the user gave; a single picture without a partner is found for Before, whichever side it was dropped on.
        var (before, after) = (isForBefore, isForAfter) switch
        {
            (true, true) => (found.Before, found.After),
            (true, false) => (found.Own ?? found.Before ?? found.After, _after),
            _ => (_before, found.Own ?? found.After ?? found.Before)
        };

        // The same place on both sides is one thing, read just now.
        if (before is not null && after is not null && before.IsPlaceOf(after)) (before, after) = isForBefore ? (before, before) : (after, after);

        var isAnother = before?.Source != _before?.Source || after?.Source != _after?.Source;
        (_before, _after) = (before, after);
        if (isAnother) (_kept, _isTurned) = ([], false);
        if (found.IsNew) StartWith(found.Stage);
        else Pair(isReread: !isAnother);
        SayWhatIsOpen();
    }

    /// <summary>Empties the comparer. No file is touched.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            (_beforeChoice, _afterChoice) = (null, null);
            (_before, _after, _isTurned, _kept) = (null, null, false, []);
            (_at, _lastPair) = (default, default);
            (_wantsAll, _notice) = (false, null);
            _set = ComparerSet.Empty;
            Judge();
        }

        Raise();
    }

    /// <summary>Before becomes After: the sources, the pairs, what is on the stage, and what is still being read for a side.</summary>
    public void Swap()
    {
        lock (_gate)
        {
            if (_before is null && _after is null) return;

            _notice = null;
            var (stage, byUser) = At();
            _isTurned = !_isTurned;
            (_before, _after) = (_after, _before);
            (_beforeChoice, _afterChoice) = (_afterChoice, _beforeChoice);
            _at = (stage.Turned, byUser);
            _lastPair = _lastPair.Turned;
            _set = MakeSet();
            Judge();
        }

        Raise();
    }

    /// <summary>
    /// Looks at everything again: the window has the focus back, and an upscale may have ended meanwhile. What is on the stage stays. A look that finds nothing
    /// new changes nothing.
    /// </summary>
    public async Task RefreshAsync()
    {
        await datasets.RefreshAsync();

        Side? before, after;
        lock (_gate)
        {
            if (_disposed) return;

            if (TakeDatasets()) Judge();
            (before, after) = (_before, _after);
            if (_isShown && _knowledge.Status == GalleryKnowledgeStatus.Unreadable) AskTheLibrary();
        }

        if (before is null && after is null) return;

        await Task.Run(() =>
        {
            var newBefore = Again(before);
            var newAfter = ReferenceEquals(before, after) ? newBefore : Again(after);
            lock (_gate)
            {
                // Something else was opened meanwhile, or the user swapped: the next look finds what is new.
                if (_disposed || !ReferenceEquals(_before, before) || !ReferenceEquals(_after, after)) return;
                if (ReferenceEquals(newBefore, before) && ReferenceEquals(newAfter, after)) return;

                var isFound = !SamePictures(before, newBefore) || !SamePictures(after, newAfter);
                (_before, _after) = (newBefore, newAfter);
                Pair(isReread: true);
                if (isFound) SayWhatIsOpen();
            }

            Raise();
        });
    }

    /// <summary>The side as it is now: the same instance when nothing is new, with the old pictures when it cannot be read.</summary>
    private Side? Again(Side? side)
    {
        if (side is null) return null;

        // A version may lie in another folder by now.
        var folder = side.Source is DatasetSource source ? FolderOf(source) ?? side.Folder : side.Folder;
        ComparerRead read;
        Exception? error = null;
        try
        {
            read = side.Source is PicturesSource pictures ? ComparerFolder.ReadPaths(pictures.Paths) : ReadFolder(folder!);
        }
        catch (Exception ex)
        {
            (read, error) = (side.Read, ex);
        }

        // Pictures that are all gone at once: their drive is off, as far as anyone can tell.
        var isUnread = error is not null || (side.Source is PicturesSource && read.Pictures.Count == 0);
        if (isUnread)
        {
            if (side.IsUnread) return side;

            logger.Warning("Image Comparer: a folder could not be read", folder ?? LogText.List(((PicturesSource)side.Source).Paths), error);
            return side with { IsUnread = true };
        }

        if (!side.Read.NotRead.SequenceEqual(read.NotRead)) SayWhatIsNotRead(read);
        var now = side with { Folder = folder, Read = read, IsUnread = false };
        return !side.IsUnread && folder == side.Folder && SamePictures(side, now) ? side : now;
    }

    private string? FolderOf(DatasetSource source)
    {
        lock (_gate)
        {
            return _datasets.FirstOrDefault(d => string.Equals(d.Name, source.Dataset, StringComparison.OrdinalIgnoreCase))
                ?.Versions.FirstOrDefault(v => v.Number == source.Version)?.Folder;
        }
    }

    private static bool SamePictures(Side? a, Side? b) =>
        ReferenceEquals(a?.Read, b?.Read)
        || (a is not null && b is not null && a.Read.Videos == b.Read.Videos && a.Read.NotRead.SequenceEqual(b.Read.NotRead) && a.Read.Pictures.SequenceEqual(b.Read.Pictures));

    // ---------- the stage ----------

    /// <summary>One pair on or back, or to the first or last, among those the search leaves. It stops at the ends.</summary>
    public void Step(CompareStep step) => Command(state =>
    {
        var listed = state.Listed;
        if (listed.Count == 0) return;

        var next = step switch
        {
            CompareStep.First => 0,
            CompareStep.Last => listed.Count - 1,
            _ when state.Index >= 0 => Math.Clamp(state.Index + (step == CompareStep.Next ? 1 : -1), 0, listed.Count - 1),
            _ => Nearest(state, step)
        };
        PutOnStage(listed[next]);
    });

    /// <summary>
    /// Where to go on when the strip does not hold what is on the stage: after two the user chose himself to the pair he was at, from a pair the search hides
    /// to the next one it leaves.
    /// </summary>
    private int Nearest(ComparerState state, CompareStep step)
    {
        var listed = state.Listed;
        if (!state.IsPair && IndexIn(listed, _lastPair) is >= 0 and var last) return last;

        // The strip holds the very pairs of the whole list, in its order.
        var at = IndexIn(state.Pairs, _lastPair);
        var before = 0;
        for (var place = 0; place < at && before < listed.Count; place++)
        {
            if (ReferenceEquals(listed[before], state.Pairs[place])) before++;
        }

        return step == CompareStep.Next ? Math.Min(before, listed.Count - 1) : Math.Max(0, before - 1);
    }

    /// <summary>A pair of the strip.</summary>
    public void Open(ComparerPair pair)
    {
        ArgumentNullException.ThrowIfNull(pair);

        Command(state =>
        {
            if (IndexIn(state.Pairs, PlaceOf(pair)) >= 0) PutOnStage(pair);
        });
    }

    /// <summary>A picture of "All pictures" on this side; the other side keeps its own.</summary>
    public void Pick(ComparerSide side, ComparerPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        Command(state =>
        {
            // With nothing on the stage he starts anew: what SFW mode hides is no other half for it.
            var stage = (state.ShownBefore ?? state.ShownAfter) is null ? default : OnStage().Place;
            var place = _set.Now(side == ComparerSide.Before ? stage with { Before = picture.Media } : stage with { After = picture.Media });
            if ((side == ComparerSide.Before ? place.Before : place.After) is not null) _at = (place, true);
        });
    }

    /// <summary>Keeps the two on the stage as a pair, in place of the one its result was in (After; Before after a swap), until a source is another one.</summary>
    public void AddPair() => Command(state =>
    {
        if (!state.CanAdd) return;

        var place = new ComparerPlace(state.ShownBefore!.Media, state.ShownAfter!.Media);
        var kept = _isTurned ? place.Turned : place;
        _kept.RemoveAll(p => ComparerPlace.IsSame(p.After, kept.After));
        _kept.Add(kept);

        // Whoever works in the two rows stays there, also when this is the first pair.
        _wantsAll = state.ShowsAll;
        _at = (place, true);
        _set = MakeSet();
        Judge();
    });

    /// <summary>"All pictures", or the pairs. While there is no pair, "All pictures" is open by itself.</summary>
    public void ShowAllPictures(bool all) => Command(_ => _wantsAll = all);

    /// <summary>Narrows the strip by a file name. What is on the stage stays.</summary>
    public void SearchFor(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = text.Trim();
        lock (_gate)
        {
            if (_search == text) return;

            _search = text;
            Compose();
        }

        Raise();
    }

    /// <summary>The user wants to see the two on the stage, though nobody has checked them. Never saved.</summary>
    public void Unblur() => Command(state =>
    {
        if (state.ShownBefore is { } before) _unblurred.Add(before.Media);
        if (state.ShownAfter is { } after) _unblurred.Add(after.Media);
        Judge();
    });

    /// <summary>The same for everything that is blurred now.</summary>
    public void UnblurAll() => Command(_ =>
    {
        foreach (var picture in _judged!.BeforePictures.Concat(_judged.AfterPictures).Where(p => p.IsBlurred)) _unblurred.Add(picture.Media);
        foreach (var pair in _judged.Pairs.Where(p => p.IsBlurred)) _unblurred.UnionWith([pair.Before.Media, pair.After.Media]);
        Judge();
    });

    private void Command(Action<ComparerState> command)
    {
        lock (_gate)
        {
            if (_disposed) return;

            _notice = null;
            command(Compose());
            Compose();
        }

        Raise();
    }

    // ---------- working it out, under the lock ----------

    private void PutOnStage(ComparerPair pair) => _at = (PlaceOf(pair), false);

    private static ComparerPlace PlaceOf(ComparerPair pair) => new(pair.Before.Media, pair.After.Media);

    /// <summary>What the user sees, else what SFW mode hides from him.</summary>
    private (ComparerPlace Place, bool ByUser) OnStage() =>
        _state is { } state && (state.ShownBefore ?? state.ShownAfter) is not null
            ? (new ComparerPlace(state.ShownBefore?.Media, state.ShownAfter?.Media), _at.ByUser && !state.IsPair)
            : _at;

    /// <summary>What the user is at: what SFW mode hides stays it, for the way back, as long as he goes nowhere else. Else what he sees.</summary>
    private (ComparerPlace Place, bool ByUser) At()
    {
        var isPair = _set.IndexOf(_at.Place) >= 0;
        return isPair || (_at.ByUser && _set.Now(_at.Place) is { Before: not null, After: not null }) ? (_at.Place, !isPair) : OnStage();
    }

    private ComparerSet MakeSet()
    {
        var isOnePlace = _before is not null && ReferenceEquals(_before, _after);
        return new ComparerSet(_before?.Read.Pictures ?? [], _after?.Read.Pictures ?? [], isOnePlace, _isTurned, _kept, _before?.Source is PicturesSource);
    }

    /// <summary>The pairs of what is open now, and what of them stays on the stage.</summary>
    /// <param name="isReread">The sources are the same as before.</param>
    private void Pair(bool isReread)
    {
        var now = MakeSet();
        var (stage, byUser) = At();
        if (!isReread || now.Now(stage) is not { Before: not null, After: not null }) (stage, byUser) = OnStage();
        var index = isReread ? _set.IndexOf(stage) : 0;
        _set = now;
        _at = (_set.StayAt(stage, index, isReread && byUser), isReread && byUser);
        Judge();
    }

    private void StartWith(ComparerPlace stage)
    {
        _set = MakeSet();
        _at = (_set.StayAt(stage, 0, keepsTheUsersTwo: false), false);
        (_lastPair, _wantsAll) = (default, false);
        Judge();
    }

    private void Judge()
    {
        var mode = modes.Mode;
        var verdicts = new Dictionary<string, ComparerVerdict>(StringComparer.OrdinalIgnoreCase);

        // A picture in pairs is judged by the best of them: the others are hidden, and it is not.
        var inPairs = new Dictionary<string, ComparerVerdict>(StringComparer.OrdinalIgnoreCase);
        var pairs = new List<ComparerPair>(_set.Pairs.Count);
        var places = new List<int>(_set.Pairs.Count);
        int hiddenPairs = 0, blurredPairs = 0, notAnswered = 0;
        for (var place = 0; place < _set.Pairs.Count; place++)
        {
            var (pair, isByHand) = _set.Pairs[place];
            var verdict = Worse(VerdictOf(pair.Before), VerdictOf(pair.After));
            Note(pair.Before, verdict);
            Note(pair.After, verdict);
            if (verdict == ComparerVerdict.Nsfw) hiddenPairs++;
            else if (verdict == ComparerVerdict.NotAnswered) notAnswered++;
            else
            {
                var isBlurred = verdict == ComparerVerdict.NotChecked;
                if (isBlurred) blurredPairs++;
                pairs.Add(new ComparerPair(Picture(pair.Before, isBlurred), Picture(pair.After, isBlurred), isByHand));
                places.Add(place);
            }
        }

        var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int unpaired = 0, pictures = 0, hiddenPictures = 0, blurredPictures = 0;
        var before = Row(_set.Before);
        var after = ReferenceEquals(_set.After, _set.Before) ? before : Row(_set.After);

        _judged = new Judged(
            mode, Opened(_before), Opened(_after), pairs, places, before, after,
            unpaired, pictures, hiddenPairs, hiddenPictures, blurredPairs, blurredPictures, notAnswered);
        Compose();

        List<ComparerPicture> Row(IReadOnlyList<DatasetMedia> all)
        {
            var row = new List<ComparerPicture>(all.Count);
            foreach (var media in all)
            {
                var isPaired = _set.IsPaired(media);
                var verdict = VerdictOf(media);
                if (isPaired) verdict = Worse(verdict, inPairs[media.Path]);
                var isShown = verdict is ComparerVerdict.Safe or ComparerVerdict.NotChecked;
                var isBlurred = verdict == ComparerVerdict.NotChecked;
                if (isShown) row.Add(Picture(media, isBlurred));

                // One that is on both sides counts once.
                if (!counted.Add(media.Path)) continue;
                if (isShown) pictures++;
                if (isPaired) continue;

                if (verdict == ComparerVerdict.Nsfw) hiddenPictures++;
                else if (verdict == ComparerVerdict.NotAnswered) notAnswered++;
                else
                {
                    unpaired++;
                    if (isBlurred) blurredPictures++;
                }
            }

            return row;
        }

        ComparerPicture Picture(DatasetMedia media, bool isBlurred) => new(media, _judge.PlaceOf(media), isBlurred, !_set.IsPaired(media));

        ComparerOpened? Opened(Side? side) => side is null
            ? null
            : new ComparerOpened(side.Source, side.Read.Pictures.Count, mode == ContentMode.Sfw && side.Folder is { } folder && _judge.IsNsfw(folder));

        void Note(DatasetMedia media, ComparerVerdict verdict) =>
            inPairs[media.Path] = inPairs.TryGetValue(media.Path, out var other) && other < verdict ? other : verdict;

        ComparerVerdict VerdictOf(DatasetMedia media)
        {
            if (mode == ContentMode.Nsfw) return ComparerVerdict.Safe;
            if (verdicts.TryGetValue(media.Path, out var known)) return known;

            var verdict = _judge.Judge(media, _known);
            if (verdict == ComparerVerdict.NotChecked && _unblurred.Contains(media)) verdict = ComparerVerdict.Safe;
            verdicts.Add(media.Path, verdict);
            return verdict;
        }
    }

    private static ComparerVerdict Worse(ComparerVerdict a, ComparerVerdict b) => a > b ? a : b;

    /// <summary>The state from what is judged, the search and the stage. Judges anew when the content mode is another one.</summary>
    private ComparerState Compose()
    {
        if (_judged is null || _judged.Mode != modes.Mode)
        {
            Judge();
            return _state!;
        }

        var judged = _judged;
        IReadOnlyList<ComparerPair> listed =
            _search.Length == 0 ? judged.Pairs : [.. judged.Pairs.Where(p => IsFound(p.Before) || IsFound(p.After))];
        var (before, after, isPair) = Shown(judged);
        var shown = new ComparerPlace(before?.Media, after?.Media);
        if (isPair) _lastPair = shown;

        var state = new ComparerState
        {
            Mode = judged.Mode,
            Before = judged.Before,
            After = judged.After,
            Pairs = judged.Pairs,
            Listed = listed,
            BeforePictures = Searched(judged.BeforePictures),
            AfterPictures = Searched(judged.AfterPictures),
            Unpaired = judged.Unpaired,
            Pictures = judged.Pictures,
            Videos = (_before?.Videos ?? 0) + (ReferenceEquals(_before, _after) ? 0 : _after?.Videos ?? 0),
            NotRead = (_before?.NotRead ?? 0) + (ReferenceEquals(_before, _after) ? 0 : _after?.NotRead ?? 0),
            HiddenPairs = judged.HiddenPairs,
            HiddenPictures = judged.HiddenPictures,
            BlurredPairs = judged.BlurredPairs,
            BlurredPictures = judged.BlurredPictures,
            NotAnswered = judged.NotAnswered,
            Knowledge = _knowledge,
            ShownBefore = before,
            ShownAfter = after,
            Index = isPair ? IndexIn(listed, shown) : -1,
            IsPair = isPair,
            CanAdd = before is not null && after is not null && !isPair && !ComparerPlace.IsSame(before.Media, after.Media),
            ShowsAll = _wantsAll || (_set.Pairs.Count == 0 && (_before ?? _after) is not null),
            HasPairs = _set.Pairs.Count > 0,
            Search = _search,
            IsReading = (_beforeChoice ?? _afterChoice) is not null,
            Notice = _notice,
            Problem = _before?.IsUnread == true || _after?.IsUnread == true ? ComparerWords.LastLookText : null
        };
        Volatile.Write(ref _state, state);
        return state;

        bool IsFound(ComparerPicture picture) => GalleryArrange.Matches(picture.Media.Name, _search);

        IReadOnlyList<ComparerPicture> Searched(IReadOnlyList<ComparerPicture> row) => _search.Length == 0 ? row : [.. row.Where(IsFound)];
    }

    /// <summary>
    /// What is on the stage in this mode: what the user is at; when the mode hides it, the next pair it shows; without any pair the first two pictures.
    /// </summary>
    private (ComparerPicture? Before, ComparerPicture? After, bool IsPair) Shown(Judged judged)
    {
        var at = _at.Place;
        var place = _set.IndexOf(at);
        if (place < 0)
        {
            var (before, after) = (In(judged.BeforePictures, at.Before), In(judged.AfterPictures, at.After));
            var isAllThere = (before is not null || at.Before is null) && (after is not null || at.After is null) && (before ?? after) is not null;
            if (_set.Pairs.Count == 0)
            {
                before ??= judged.BeforePictures.FirstOrDefault(p => !ComparerPlace.IsSame(p.Media, after?.Media));
                after ??= judged.AfterPictures.FirstOrDefault(p => !ComparerPlace.IsSame(p.Media, before?.Media));
                isAllThere = true;
            }

            if (isAllThere)
            {
                // Judged as one, like a pair.
                var isBlurred = before?.IsBlurred == true || after?.IsBlurred == true;
                return (before is null ? null : before with { IsBlurred = isBlurred }, after is null ? null : after with { IsBlurred = isBlurred }, false);
            }

            place = Math.Max(0, _set.IndexOf(_lastPair));
        }

        if (judged.Pairs.Count == 0) return (null, null, false);

        // The next one is chosen once: he keeps seeing it, whatever comes between the two.
        if (!judged.Places.Contains(place) && IndexIn(judged.Pairs, _lastPair) is >= 0 and var seen) return (judged.Pairs[seen].Before, judged.Pairs[seen].After, true);

        var next = judged.Places.TakeWhile(p => p < place).Count();
        var pair = judged.Pairs[Math.Min(next, judged.Pairs.Count - 1)];
        return (pair.Before, pair.After, true);

        static ComparerPicture? In(IReadOnlyList<ComparerPicture> row, DatasetMedia? media) =>
            media is null ? null : row.FirstOrDefault(p => ComparerPlace.IsSame(p.Media, media));
    }

    private static int IndexIn(IReadOnlyList<ComparerPair> pairs, ComparerPlace place)
    {
        for (var index = 0; index < pairs.Count; index++)
        {
            if (ComparerPlace.IsSame(pairs[index].Before.Media, place.Before) && ComparerPlace.IsSame(pairs[index].After.Media, place.After)) return index;
        }

        return -1;
    }

    private void SayWhatIsOpen()
    {
        var alone = new HashSet<string>(_set.Before.Concat(_set.After).Where(p => !_set.IsPaired(p)).Select(p => p.Path), StringComparer.OrdinalIgnoreCase);
        logger.Info(
            $"Image Comparer: {LogText.Count(_set.Pairs.Count, "pair", "pairs")}, {LogText.Count(alone.Count, "picture", "pictures")} without a partner",
            $"Before: {Name(_before)}\nAfter: {Name(_after)}");

        static string Name(Side? side) => side switch
        {
            null => "nothing",
            { Folder: { } folder } => folder,
            { Source: PicturesSource pictures } => LogText.List(pictures.Paths, 10) ?? "nothing",
            _ => "nothing"
        };
    }

    // ---------- what the others say ----------

    /// <summary>The datasets as they were read last. A dataset folder that cannot be read says nothing new. Under the lock.</summary>
    private bool TakeDatasets()
    {
        if (datasets.Current.Datasets is not { } now || ReferenceEquals(now, _datasets)) return false;

        (_datasets, _judge) = (now, new ComparerJudge(now, _judge));
        return true;
    }

    private void OnDatasetsChanged()
    {
        lock (_gate)
        {
            if (!_isShown || !TakeDatasets()) return;

            Judge();
        }

        Raise();
    }

    /// <summary>
    /// The library may know something else now. It is asked for as long as the page is there, in either mode, so that a switch to SFW needs no wait.
    /// </summary>
    private void AskTheLibrary()
    {
        int visit;
        lock (_gate)
        {
            if (_disposed || !_isShown) return;
            if (_asking)
            {
                _askAgain = true;
                return;
            }

            _asking = true;
            visit = _visit;
        }

        _ = Task.Run(() => AskTheLibraryAsync(visit));
    }

    private async Task AskTheLibraryAsync(int visit)
    {
        while (true)
        {
            var (state, known) = await GalleryKnowledgeReader.AskAsync(marks, database, static () => { }, (wait, ct) => RetryWait(wait, ct), _life.Token);
            bool again;
            lock (_gate)
            {
                // The page went meanwhile, and may be back already: that visit asks for itself.
                if (_disposed || visit != _visit) return;

                (_knowledge, _known) = (state, known);
                Judge();
                again = _askAgain;
                (_asking, _askAgain) = (again, false);
            }

            Raise();
            if (!again) return;
        }
    }

    private void Raise()
    {
        if (!_disposed) Changed?.Invoke();
    }

    public void Dispose()
    {
        Hide();
        lock (_gate) _disposed = true;
        _life.Cancel();
    }
}
