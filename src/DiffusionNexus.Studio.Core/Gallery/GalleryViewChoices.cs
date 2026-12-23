namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>The Gallery's order (#76). The names are the settings file's words, as for every choice here.</summary>
public enum GallerySort
{
    NewestFirst,
    OldestFirst,
    NameAToZ,
    NameZToA,
}

/// <summary>How far back the Gallery shows files, by the day they were created.</summary>
public enum GalleryDateRange
{
    AllTime,
    Last10Days,
    Last30Days,
    Last3Months,
    Last6Months,
    ThisYear,
}

/// <summary>What the Gallery's headings are for.</summary>
public enum GalleryGrouping
{
    None,
    Day,
    Week,
    Month,
    Year,
    Folder,
}

/// <summary>Which files the Gallery shows.</summary>
public enum GalleryKinds
{
    All,
    Pictures,
    Videos,
}

/// <summary>Everything the Gallery's toolbar holds (#76), as it is saved.</summary>
/// <param name="FavoritesOnly">Files without a star are hidden (#77).</param>
/// <param name="TileSize">How high a tile is in Showcase, and how wide a column is at least in Grid and Masonry, in px. Always one of the slider's steps.</param>
public sealed record GalleryViewSetting(
    GallerySort Sort, GalleryDateRange Date, GalleryGrouping Group, GalleryKinds Kinds, bool IncludeSubFolders, bool FavoritesOnly,
    int TileSize)
{
    /// <summary>The slider's ends and its steps.</summary>
    public const int MinTileSize = 120, MaxTileSize = 360, TileSizeStep = 20;

    /// <summary>The first start: everything, newest first. The old app's "Last 3 months" hid most of a gallery without a word.</summary>
    public static GalleryViewSetting Default { get; } = new(
        GallerySort.NewestFirst, GalleryDateRange.AllTime, GalleryGrouping.None, GalleryKinds.All, IncludeSubFolders: true, FavoritesOnly: false,
        TileSize: 180);

    /// <inheritdoc cref="GalleryViewSetting" path="/param[@name='TileSize']"/>
    public int TileSize { get; init => field = NearestStep(value); } = NearestStep(TileSize);

    /// <summary>The same files in the same order and groups: only the tiles' size may differ.</summary>
    public bool ArrangesLike(GalleryViewSetting other) => this with { TileSize = other.TileSize } == other;

    /// <summary>
    /// What a session that started without the saved choices goes on with once it has them: whatever is still as at the first start
    /// is as saved.
    /// </summary>
    public GalleryViewSetting Over(GalleryViewSetting saved) => new(
        Sort == Default.Sort ? saved.Sort : Sort,
        Date == Default.Date ? saved.Date : Date,
        Group == Default.Group ? saved.Group : Group,
        Kinds == Default.Kinds ? saved.Kinds : Kinds,
        IncludeSubFolders == Default.IncludeSubFolders ? saved.IncludeSubFolders : IncludeSubFolders,
        FavoritesOnly == Default.FavoritesOnly ? saved.FavoritesOnly : FavoritesOnly,
        TileSize == Default.TileSize ? saved.TileSize : TileSize);

    private static int NearestStep(int size) =>
        MinTileSize + (Math.Clamp(size, MinTileSize, MaxTileSize) - MinTileSize + TileSizeStep / 2) / TileSizeStep * TileSizeStep;
}
