using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Comparing;

public enum ComparerSide
{
    Before,
    After
}

public enum CompareStep
{
    Previous,
    Next,
    First,
    Last
}

/// <summary>Where the pictures of one side come from (#113). Two that are equal are one place.</summary>
public abstract record ComparerSource;

/// <summary>A version of a dataset.</summary>
public sealed record DatasetSource(string Dataset, int Version) : ComparerSource;

/// <summary>A folder the user chose. Its sub-folders are not read.</summary>
public sealed record FolderSource(string Folder) : ComparerSource;

/// <summary>Pictures that were dropped or sent. The same list is the same source.</summary>
/// <param name="Paths">Files, and folders among them.</param>
public sealed record PicturesSource(IReadOnlyList<string> Paths) : ComparerSource;

/// <summary>A picture another page sends here.</summary>
/// <param name="IsUnblurred">The user chose to see it there, though nobody has checked it.</param>
public sealed record SentPicture(DatasetMedia Media, bool IsUnblurred);

/// <summary>What a side's row says about its source.</summary>
/// <param name="Pictures">How many pictures are in it, also those SFW mode hides.</param>
/// <param name="IsHidden">SFW mode hides the source itself: nothing may name it.</param>
public sealed record ComparerOpened(ComparerSource Source, int Pictures, bool IsHidden);

/// <summary>A picture as the page shows it.</summary>
/// <param name="Place">Where it is from: "Portraits V2", or the name of its folder.</param>
/// <param name="IsBlurred">SFW mode, and nobody has checked it, or the picture it is shown with.</param>
/// <param name="IsUnpaired">It is in no pair.</param>
public sealed record ComparerPicture(DatasetMedia Media, string Place, bool IsBlurred, bool IsUnpaired);

/// <summary>Two pictures that belong together. They are judged as one: both are blurred or none.</summary>
/// <param name="IsByHand">The user put them together.</param>
public sealed record ComparerPair(ComparerPicture Before, ComparerPicture After, bool IsByHand)
{
    public bool IsBlurred => After.IsBlurred;
}

/// <summary>
/// What the Image Comparer shows (#113), worked out once per change and replaced as one value. The numbers agree with what is drawn: a picture
/// in a hidden pair is in <see cref="HiddenPairs"/>, one without a partner in <see cref="HiddenPictures"/>, and none is in both.
/// </summary>
public sealed record ComparerState
{
    /// <summary>The content mode this was worked out for.</summary>
    public required ContentMode Mode { get; init; }

    /// <summary>Null: nothing is open on this side.</summary>
    public required ComparerOpened? Before { get; init; }

    public required ComparerOpened? After { get; init; }

    /// <summary>What the content mode shows, by After's name, after a swap by Before's.</summary>
    public required IReadOnlyList<ComparerPair> Pairs { get; init; }

    /// <summary>What the search leaves of <see cref="Pairs"/>: the strip.</summary>
    public required IReadOnlyList<ComparerPair> Listed { get; init; }

    /// <summary>The row of Before under "All pictures", searched: those without a partner first, the others in the order of the pairs.</summary>
    public required IReadOnlyList<ComparerPicture> BeforePictures { get; init; }

    public required IReadOnlyList<ComparerPicture> AfterPictures { get; init; }

    /// <summary>How many of the shown pictures are in no pair. One that is on both sides counts once.</summary>
    public required int Unpaired { get; init; }

    /// <summary>The pictures of both sides that are shown, each once, whatever the search says.</summary>
    public required int Pictures { get; init; }

    /// <summary>How many videos were left out.</summary>
    public required int Videos { get; init; }

    /// <summary>How many of the files that were dropped or sent are gone, or cannot be read.</summary>
    public required int NotRead { get; init; }

    /// <summary>How many pairs SFW mode hides.</summary>
    public required int HiddenPairs { get; init; }

    /// <summary>How many pictures without a partner SFW mode hides.</summary>
    public required int HiddenPictures { get; init; }

    public required int BlurredPairs { get; init; }

    /// <summary>How many pictures without a partner are blurred.</summary>
    public required int BlurredPictures { get; init; }

    /// <summary>How many pairs, and pictures without a partner, wait for the library's answer. Nothing of them is shown.</summary>
    public required int NotAnswered { get; init; }

    public required GalleryKnowledgeState Knowledge { get; init; }

    /// <summary>What is on the stage; null for an empty side.</summary>
    public required ComparerPicture? ShownBefore { get; init; }

    public required ComparerPicture? ShownAfter { get; init; }

    /// <summary>The place of what is on the stage in <see cref="Listed"/>; -1 when it is not in it.</summary>
    public required int Index { get; init; }

    /// <summary>What is on the stage is one of <see cref="Pairs"/>.</summary>
    public required bool IsPair { get; init; }

    /// <summary>What is on the stage can be kept as a pair.</summary>
    public required bool CanAdd { get; init; }

    /// <summary>"All pictures" is open instead of the pairs.</summary>
    public required bool ShowsAll { get; init; }

    /// <summary>There is a pair, shown or not.</summary>
    public required bool HasPairs { get; init; }

    public required string Search { get; init; }

    /// <summary>Something that was chosen is being read. What was open stays meanwhile.</summary>
    public required bool IsReading { get; init; }

    /// <summary>What came of the last command, when it changed nothing. It goes with the next one.</summary>
    public required string? Notice { get; init; }

    /// <summary>What is wrong until it is right again.</summary>
    public required string? Problem { get; init; }

    public bool IsEmpty => Before is null && After is null;
}
