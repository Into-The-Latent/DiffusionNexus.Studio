namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

public enum PictureCheckPhase
{
    /// <summary>No run yet, or the last one's end was read.</summary>
    Idle,

    /// <summary>It works out what is to be done and looks at the tagger's files.</summary>
    Preparing,

    /// <summary>The tagger is being downloaded.</summary>
    Fetching,

    /// <summary>The tagger's model is being loaded.</summary>
    Loading,

    Checking,

    /// <summary>Every picture was looked at.</summary>
    Completed,

    /// <summary>The user stopped it. What was checked is saved.</summary>
    Stopped,

    /// <summary>It ended by itself before the last picture, or did not begin; <see cref="PictureCheckProgress.Message"/> says why.</summary>
    Failed
}

/// <summary>Where a run of "Check my pictures" stands (#82).</summary>
/// <param name="Done">While it runs: the pictures that were looked at. At its end: those whose rating is saved.</param>
/// <param name="Total">The pictures it is about.</param>
/// <param name="NotChecked">Of those it looked at, how many could not be checked.</param>
public sealed record PictureCheckProgress(PictureCheckPhase Phase, int Done = 0, int Total = 0, int NotChecked = 0)
{
    /// <summary>Of those it looked at, how many are animated and were left out (<see cref="AnimatedPicture"/>).</summary>
    public int Animated { get; init; }

    /// <summary>While the tagger is downloaded: how much is there, and how much there is.</summary>
    public (long There, long All) Bytes { get; init; }

    /// <summary>How long it will still take, by the speed so far; null as long as that would be a guess.</summary>
    public TimeSpan? Left { get; init; }

    /// <summary>At its end: the folders whose pictures it could not know of.</summary>
    public UnreadFolders Unread { get; init; }

    /// <summary>At its end: there was no picture at all in the folders that could be read.</summary>
    public bool FoundNone { get; init; }

    /// <summary>Why it ended. Never names a file or a folder: SFW mode shows it too.</summary>
    public string? Message { get; init; }

    public bool IsRunning => Phase is PictureCheckPhase.Preparing or PictureCheckPhase.Fetching or PictureCheckPhase.Loading or PictureCheckPhase.Checking;

    public bool IsEnd => Phase is PictureCheckPhase.Completed or PictureCheckPhase.Stopped or PictureCheckPhase.Failed;
}

/// <summary>The gallery folders that could not be read, in numbers: nobody can say then that "every picture" is checked.</summary>
/// <param name="GalleryFolders">Whole gallery folders (<see cref="GalleryListState.NotReachable"/>).</param>
/// <param name="Inside">Folders inside the others (<see cref="GalleryListState.FoldersNotRead"/>).</param>
public readonly record struct UnreadFolders(int GalleryFolders, int Inside)
{
    public bool Any => GalleryFolders > 0 || Inside > 0;
}

/// <summary>What a run would do, for the question before it.</summary>
/// <param name="Unchecked">The pictures without a rating that counts: nobody has checked them, or they changed since.</param>
/// <param name="All">All pictures of the gallery folders.</param>
/// <param name="BytesToFetch">How much of the tagger has to be downloaded first; 0: it is there.</param>
public sealed record PictureCheckPlan(int Unchecked, int All, long BytesToFetch)
{
    /// <summary>How many of <see cref="Unchecked"/> the user has marked himself. The page does not count these as not checked; a run looks at them.</summary>
    public int UncheckedMarked { get; init; }

    /// <summary>The same of <see cref="All"/>.</summary>
    public int AllMarked { get; init; }

    public UnreadFolders Unread { get; init; }
}

/// <summary>
/// "Check my pictures" (#82): Studio's own tagger looks at the pictures of the gallery folders and saves each one's rating and tags. One run at a
/// time in the whole app; it goes on whatever page is open. A singleton; an interface so that pages can be tested without it.
/// </summary>
public interface IPictureChecks
{
    /// <summary>Safe to read from any thread.</summary>
    PictureCheckProgress Current { get; }

    /// <summary>After every change of <see cref="Current"/>, on any thread: a page goes to its own dispatcher.</summary>
    event Action? Changed;

    /// <summary>What a run would do now. Throws when the library cannot be asked.</summary>
    Task<PictureCheckPlan> PlanAsync(CancellationToken ct = default);

    /// <summary>
    /// Begins a run in the background and returns at once. One that runs goes on, and this one is not begun. Never throws: whatever is in the way is
    /// the run's end.
    /// </summary>
    /// <param name="allAgain">Every picture, also those that are checked. An old rating stays until the new one is saved.</param>
    void Start(bool allAgain);

    /// <summary>Asks the run to stop. What was checked by then is saved. Nothing when none runs.</summary>
    void Stop();

    /// <summary>The end of the last run was read: <see cref="Current"/> is idle again. Nothing while one runs.</summary>
    void Forget();
}
