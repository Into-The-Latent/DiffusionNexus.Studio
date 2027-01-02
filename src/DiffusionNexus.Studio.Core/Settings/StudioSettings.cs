using System.Text;
using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>What Studio keeps in its settings file.</summary>
/// <param name="Channel">The update channel the user picked.</param>
/// <param name="SidebarCollapsed">Whether the sidebar shows only its icons (slice 2). Absent in slice 1 files: open.</param>
/// <param name="ContentMode">The SFW / NSFW mode it was left in (slice 3). Missing or unusable: SFW.</param>
/// <param name="StartMode">The mode Studio starts in (slice 3). Missing: as it was left. There but unusable: SFW.</param>
/// <param name="LegacyDatabasePath">The old app's database, when the user picked one (slice 6). Missing or unusable: null, so the default path applies.</param>
/// <param name="Imported">The settings brought over from the old app (slice 6). Null here means none: the property is never null.</param>
/// <param name="LoraViewerBaseModels">The LoRA Viewer's saved base-model filter (slice 6), in the order saved. Missing or unusable: null, no saved filter.</param>
/// <param name="LoraViewerSort">The sort order the LoRA Viewer was left in (#30). Missing or unusable: by name.</param>
/// <param name="DatasetsFlattened">Whether the Datasets page shows a card for every version (#36). Missing or unusable: one per dataset.</param>
/// <param name="AiToolkitFolder">The AI-Toolkit the user exports datasets to (#36). Missing or unusable: null, so the export asks.</param>
/// <param name="LoraDownloadFolder">The LoRA folder the user chose for downloads (#42). Missing or unusable: null, so the first enabled one.</param>
/// <param name="LoraSortByBaseModel">Whether a downloaded LoRA goes into a subfolder named after its base model (#42). Missing or unusable: on.</param>
/// <param name="LoraSortByCategory">Whether a downloaded LoRA goes into a subfolder named after its category (#42). Missing or unusable: on.</param>
/// <param name="DownloadsAtOnce">How many downloads run at the same time, 1 to 4 (#43). Missing or unusable: 2.</param>
/// <param name="BrowseCivitaiFilter">Browse Civitai's saved filter (#44). Missing or unusable: null, no saved filter.</param>
/// <param name="GalleryLayout">How the Gallery lays its tiles out (#74). Missing or unusable: Showcase.</param>
/// <param name="GalleryView">What the Gallery's toolbar was left at (#76). Null here means the first start's: the property is never null.</param>
/// <param name="ComparerView">How the Image Comparer shows a pair (#113). Missing or unusable: Slider.</param>
/// <param name="ComparerBar">What the Image Comparer's bar of pictures does (#113). Missing or unusable: Shown.</param>
/// <param name="EngineFolder">Where Studio's engine is, or is being installed (#117). Missing or unusable: null, there is none.</param>
/// <param name="CaptionDialog">What the caption dialog was left at (#117). Null here means the first start's: the property is never null.</param>
/// <param name="Installations">The AI programs on this PC that Studio starts (#166). Null here means none: the property is never null.</param>
/// <param name="OldInstallationsSettled">The old app's installations were taken over, or the user does not want them (#166). Missing or unusable: not yet.</param>
/// <param name="CaptionPresets">The user's own ways to write captions (#173). Null here means none: the property is never null.</param>
public sealed record StudioSettings(
    UpdateChannel Channel,
    bool SidebarCollapsed = false,
    ContentMode ContentMode = ContentMode.Sfw,
    StartMode StartMode = StartMode.AsLeft,
    string? LegacyDatabasePath = null,
    ImportedSettings? Imported = null,
    IReadOnlyList<string>? LoraViewerBaseModels = null,
    LoraSort LoraViewerSort = LoraSort.NameAsc,
    bool DatasetsFlattened = false,
    string? AiToolkitFolder = null,
    string? LoraDownloadFolder = null,
    bool LoraSortByBaseModel = true,
    bool LoraSortByCategory = true,
    int DownloadsAtOnce = StudioSettings.DefaultDownloadsAtOnce,
    BrowseFilterSetting? BrowseCivitaiFilter = null,
    GalleryLayout GalleryLayout = GalleryLayout.Showcase,
    GalleryViewSetting? GalleryView = null,
    CompareLayout ComparerView = CompareLayout.Slider,
    CompareBar ComparerBar = CompareBar.Shown,
    string? EngineFolder = null,
    CaptionDialogSetting? CaptionDialog = null,
    IReadOnlyList<InstallationSetting>? Installations = null,
    bool OldInstallationsSettled = false,
    IReadOnlyList<CaptionPreset>? CaptionPresets = null)
{
    /// <summary>Two downloads at a time unless the user picks another number (owner decision, 2026-12-18).</summary>
    public const int DefaultDownloadsAtOnce = 2;

    /// <summary>The numbers the setting takes.</summary>
    public const int MinDownloadsAtOnce = 1, MaxDownloadsAtOnce = 4;

    /// <summary>Never null, so readers need no check: a file without these keys gives a record of nulls.</summary>
    public ImportedSettings Imported { get; init; } = Imported ?? ImportedSettings.None;

    /// <summary>Never null: a file without the key gives the defaults.</summary>
    public GalleryViewSetting GalleryView { get; init; } = GalleryView ?? GalleryViewSetting.Default;

    /// <summary>Never null: a file without the key gives the defaults.</summary>
    public CaptionDialogSetting CaptionDialog { get; init; } = CaptionDialog ?? CaptionDialogSetting.Default;

    /// <summary>Never null: a file without the key gives none.</summary>
    public IReadOnlyList<InstallationSetting> Installations { get; init; } = Installations ?? [];

    /// <summary>Never null: a file without the key gives none.</summary>
    public IReadOnlyList<CaptionPreset> CaptionPresets { get; init; } = CaptionPresets ?? [];
}

/// <summary>One installation as it is in the file (#166).</summary>
/// <param name="Kind">The name of an <see cref="Installations.InstallationKind"/>. Text, so that one a newer Studio knows stays as it is.</param>
/// <param name="Script">What starts it, from its folder on; null: Studio starts it directly.</param>
public sealed record InstallationSetting(string Id, string Name, string Folder, string Kind, string? Script = null, bool IsForTraining = false);

/// <summary>What the caption dialog was left at (#117). The trigger word is not in it: it belongs to a dataset.</summary>
/// <param name="Instruction">The whole text, also a style's or one made from the user's choices (<see cref="CaptionAsk"/>): which it is follows from it.</param>
/// <param name="MostWords">Null: as many as the model likes.</param>
/// <param name="LeaveOut">Words separated by commas.</param>
public sealed record CaptionDialogSetting(string Instruction, int? MostWords, string LeaveOut)
{
    /// <summary>The last text the user wrote himself, whatever is used now: a choice takes its place, and it would be lost (#161). Null: none.</summary>
    public string? Own { get; init; }

    /// <summary>Its <see cref="MostWords"/>.</summary>
    public int? OwnMostWords { get; init; }

    /// <summary>Its <see cref="LeaveOut"/>. Null: not known, an older Studio has saved it.</summary>
    public string? OwnLeaveOut { get; init; }

    /// <summary>The name of the preset <see cref="Own"/> was made from by changing it (#173); null: none.</summary>
    public string? OwnPreset { get; init; }

    /// <summary>A second text beside <see cref="Own"/> (#163): the last one that came of changing one of Studio's texts or a preset. It may be a slip, and it may be meant. Null: none.</summary>
    public KeptCaption? Other { get; init; }

    /// <summary>The name of the user's preset this is, or was before it was changed (#173); null: none. It stays when that preset is deleted.</summary>
    public string? Preset { get; init; }

    /// <summary>The words to leave out that belong to no preset and to no text of the user's own (#173): they come back when one of these is left. Null: <see cref="LeaveOut"/>.</summary>
    public string? PlainLeaveOut { get; init; }

    /// <summary>The <see cref="MostWords"/> beside <see cref="PlainLeaveOut"/>; not used without it.</summary>
    public int? PlainMostWords { get; init; }

    /// <summary>Whether the user typed <see cref="PlainMostWords"/>, or without <see cref="PlainLeaveOut"/> the <see cref="MostWords"/>, no limit too: such a number stays whatever is used next. Null: it follows from the number.</summary>
    public bool? PlainIsTyped { get; init; }

    public static CaptionDialogSetting Default { get; } = new(CaptionAsk.Default.Instruction, CaptionAsk.Default.UsualWords, "");
}

/// <summary>A caption instruction that is kept beside the user's own one (#163).</summary>
/// <param name="From">What it was before it was changed: the name of a preset or of one of Studio's texts. Null: not known, or that preset was deleted.</param>
public sealed record KeptCaption(string Instruction, int? MostWords, string LeaveOut, string? From);

/// <summary>How the Gallery lays its tiles out (#74).</summary>
public enum GalleryLayout
{
    /// <summary>Rows of one height, each picture in its own proportions.</summary>
    Showcase,

    /// <summary>Squares in columns.</summary>
    Grid,

    /// <summary>Columns of one width, each picture in its own proportions, a landscape one two columns wide (#84). Last: an older Studio takes it for Showcase.</summary>
    Masonry,
}

/// <summary>
/// The settings the import brings over from the old app, one field per key. Null means the key is
/// absent or holds a value this build cannot read.
/// </summary>
/// <param name="LoraFolders"><c>loraFolders</c>: the LoRA source folders, in the old app's order.</param>
/// <param name="GalleryFolders"><c>galleryFolders</c>: the image gallery folders, in the old app's order.</param>
/// <param name="BaseModelFolders"><c>baseModelFolders</c>: the base model folders, in the old app's order.</param>
/// <param name="DatasetStoragePath"><c>datasetStoragePath</c>: where datasets are kept.</param>
/// <param name="DatasetCategories"><c>datasetCategories</c>: the dataset categories, in the old app's order.</param>
/// <param name="CivitaiApiKeyProtected"><c>civitaiApiKeyProtected</c>: the Civitai key as the old app's DPAPI text, unchanged.</param>
/// <param name="HuggingfaceApiKeyProtected"><c>huggingfaceApiKeyProtected</c>: the HuggingFace key as the old app's DPAPI text, unchanged.</param>
public sealed record ImportedSettings(
    IReadOnlyList<FolderSetting>? LoraFolders,
    IReadOnlyList<FolderSetting>? GalleryFolders,
    IReadOnlyList<BaseModelFolderSetting>? BaseModelFolders,
    string? DatasetStoragePath,
    IReadOnlyList<DatasetCategorySetting>? DatasetCategories,
    string? CivitaiApiKeyProtected,
    string? HuggingfaceApiKeyProtected)
{
    /// <summary>No key set.</summary>
    public static ImportedSettings None { get; } = new(null, null, null, null, null, null, null);

    // A record prints every member, and a settings object can end up in a log line or an error message: the two
    // protected key texts print as *** when set, and as nothing when not. StudioSettings and SettingsLoad print
    // their Imported through this.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(nameof(LoraFolders)).Append(" = ").Append(LoraFolders);
        builder.Append(", ").Append(nameof(GalleryFolders)).Append(" = ").Append(GalleryFolders);
        builder.Append(", ").Append(nameof(BaseModelFolders)).Append(" = ").Append(BaseModelFolders);
        builder.Append(", ").Append(nameof(DatasetStoragePath)).Append(" = ").Append(DatasetStoragePath);
        builder.Append(", ").Append(nameof(DatasetCategories)).Append(" = ").Append(DatasetCategories);
        builder.Append(", ").Append(nameof(CivitaiApiKeyProtected)).Append(" = ").Append(Masked(CivitaiApiKeyProtected));
        builder.Append(", ").Append(nameof(HuggingfaceApiKeyProtected)).Append(" = ").Append(Masked(HuggingfaceApiKeyProtected));
        return true;
    }

    private static string? Masked(string? key) => key is null ? null : "***";
}

/// <summary>A source folder: <c>{ path, enabled }</c>.</summary>
public sealed record FolderSetting(string Path, bool Enabled);

/// <summary>A base model folder: <c>{ path, enabled, isDefault }</c>.</summary>
public sealed record BaseModelFolderSetting(string Path, bool Enabled, bool IsDefault);

/// <summary>A dataset category: <c>{ name, description, isDefault }</c>. The description may be left out.</summary>
public sealed record DatasetCategorySetting(string Name, string? Description = null, bool IsDefault = false);

/// <summary>
/// Browse Civitai's saved filter (#44), as the file holds it: the words are the names Browse Civitai gives its choices.
/// Core does not know them; the Downloads project turns them into its filter, and an unknown word there makes the whole
/// saved filter unusable.
/// </summary>
/// <param name="BaseModels">Civitai's names, in the order saved; empty for every base model.</param>
public sealed record BrowseFilterSetting(
    string Types,
    IReadOnlyList<string> BaseModels,
    string Sort,
    string Period,
    bool ShowInstalled,
    bool ShowEarlyAccess,
    bool ShowPaid);

/// <summary>A load result. <paramref name="WasReset"/>: the file, or the channel in it, could not be used, so Stable applies.</summary>
/// <param name="IsUnread">
/// There is a file, and nothing of it could be read (another program holds it, or it is damaged): every setting is a default, and none
/// is the user's. Whoever saves several choices in one key must not write them over what the file holds (#76).
/// </param>
public sealed record SettingsLoad(StudioSettings Settings, bool WasReset, bool IsUnread = false);

public interface IStudioSettingsStore
{
    /// <summary>Never throws for a missing, unreadable or invalid file: those load as defaults.</summary>
    Task<SettingsLoad> LoadAsync(CancellationToken ct = default);

    // One save per field, each writing only its own key under one lock (the import's save is the one
    // exception: it adds all of its keys at once, so "only where absent" holds): the update channel and the
    // sidebar state are saved by different services and must never overwrite each other, also not
    // when a field holds a value this build cannot read. Both throw when the file cannot be read or
    // written; the caller decides what that means. A file that is there but unusable is replaced only
    // by a channel save; a sidebar save throws InvalidDataException instead.

    Task SaveChannelAsync(UpdateChannel channel, CancellationToken ct = default);

    Task SaveSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default);

    Task SaveContentModeAsync(ContentMode mode, CancellationToken ct = default);

    Task SaveStartModeAsync(StartMode start, CancellationToken ct = default);

    /// <summary>Sets the old app's database path; null removes the key, so the default path applies again.</summary>
    Task SaveLegacyDatabasePathAsync(string? path, CancellationToken ct = default);

    /// <summary>
    /// Sets the LoRA Viewer's saved base-model filter, in the order given; an empty list removes the key, so nothing
    /// is saved. Throws InvalidDataException for a file that is there but unusable, and ArgumentException, before
    /// anything is written, for a null or empty name (a load would not read such a list back).
    /// </summary>
    Task SaveLoraViewerBaseModelsAsync(IReadOnlyList<string> baseModels, CancellationToken ct = default);

    /// <summary>Sets the LoRA Viewer's sort order. Throws InvalidDataException for a file that is there but unusable.</summary>
    Task SaveLoraViewerSortAsync(LoraSort sort, CancellationToken ct = default);

    /// <summary>Sets the Gallery's layout (#74). Throws InvalidDataException for a file that is there but unusable.</summary>
    Task SaveGalleryLayoutAsync(GalleryLayout layout, CancellationToken ct = default);

    /// <summary>Sets how the Image Comparer shows a pair (#113). Throws InvalidDataException for a file that is there but unusable.</summary>
    Task SaveComparerViewAsync(CompareLayout layout, CancellationToken ct = default);

    /// <summary>Sets what the Image Comparer's bar of pictures does (#113). Throws InvalidDataException for a file that is there but unusable.</summary>
    Task SaveComparerBarAsync(CompareBar bar, CancellationToken ct = default);

    /// <summary>Sets the engine's folder (#117); null removes the key. Throws InvalidDataException for a file that is there but unusable.</summary>
    Task SaveEngineFolderAsync(string? path, CancellationToken ct = default);

    /// <summary>
    /// Sets what the caption dialog was left at, in one key (#117). Throws InvalidDataException for a file that is there but unusable. A load
    /// reads each part for itself.
    /// </summary>
    Task SaveCaptionDialogAsync(CaptionDialogSetting setting, CancellationToken ct = default);

    /// <summary>
    /// Sets everything the Gallery's toolbar holds, in one key (#76). Throws InvalidDataException for a file that is there but
    /// unusable. A load reads each choice for itself: one it does not know is that choice's default, and the others stay.
    /// </summary>
    Task SaveGalleryViewAsync(GalleryViewSetting view, CancellationToken ct = default);

    /// <summary>
    /// Sets Browse Civitai's saved filter (#44). Throws InvalidDataException for a file that is there but unusable, and
    /// ArgumentException, before anything is written, for a null or empty word or base model name (a load would not read
    /// such a filter back).
    /// </summary>
    Task SaveBrowseCivitaiFilterAsync(BrowseFilterSetting filter, CancellationToken ct = default);

    // The Datasets page's (#36). Like the saves above they throw InvalidDataException for a file that is there but unusable.

    /// <summary>Sets whether the Datasets page shows a card for every version.</summary>
    Task SaveDatasetsFlattenedAsync(bool flattened, CancellationToken ct = default);

    /// <summary>Sets the AI-Toolkit folder datasets are exported to.</summary>
    Task SaveAiToolkitFolderAsync(string path, CancellationToken ct = default);

    /// <summary>Sets the folder the datasets are in: the key the import brings over from the old app.</summary>
    Task SaveDatasetFolderAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// The import's one save: writes each non-null field whose key is absent from the file, all in one
    /// read-change-write under the lock, and returns the keys it wrote. A key that is there, even null,
    /// empty or unreadable, is the user's and stays as it is. Like the other saves except the channel,
    /// it throws InvalidDataException for a file that is there but unusable.
    /// </summary>
    Task<IReadOnlyList<string>> SaveImportedIfAbsentAsync(ImportedSettings settings, CancellationToken ct = default);

    // The Settings page's folders, folder rule and keys (#42), under the keys the import writes. Like the saves above
    // they throw InvalidDataException for a file that is there but unusable.

    /// <summary>
    /// Changes the LoRA folder list as it is in the file right now, in one read-change-write under the lock: THE way to change
    /// a folder list, so a page that opened before an import never writes over the folders the import added. The edit gets
    /// the current list (empty when the key is absent or unusable) and returns the new one, or null to leave the file
    /// alone. Returns the list that is in the file afterwards. An empty list is written as <c>[]</c>, never removed: an
    /// absent key would let "Import again" bring the old app's folders back. Throws ArgumentException, before anything is
    /// written, for an entry with a null path (a load would drop the whole list); an empty path already in the list stays.
    /// </summary>
    Task<IReadOnlyList<FolderSetting>> EditLoraFoldersAsync(
        Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default);

    /// <summary>The model folders' <see cref="EditLoraFoldersAsync"/>.</summary>
    Task<IReadOnlyList<BaseModelFolderSetting>> EditBaseModelFoldersAsync(
        Func<IReadOnlyList<BaseModelFolderSetting>, IReadOnlyList<BaseModelFolderSetting>?> edit, CancellationToken ct = default);

    /// <summary>The gallery folders' <see cref="EditLoraFoldersAsync"/> (#73).</summary>
    Task<IReadOnlyList<FolderSetting>> EditGalleryFoldersAsync(
        Func<IReadOnlyList<FolderSetting>, IReadOnlyList<FolderSetting>?> edit, CancellationToken ct = default);

    /// <summary>The installations' <see cref="EditLoraFoldersAsync"/> (#166).</summary>
    Task<IReadOnlyList<InstallationSetting>> EditInstallationsAsync(
        Func<IReadOnlyList<InstallationSetting>, IReadOnlyList<InstallationSetting>?> edit, CancellationToken ct = default);

    /// <summary>The caption presets' <see cref="EditLoraFoldersAsync"/> (#173). An entry nobody can read stays in the file.</summary>
    /// <param name="follow">What becomes of the caption dialog's setting, with the presets as they were: it may be of the one that is changed. In the same write, or the dialog would bring the old text back.</param>
    Task<IReadOnlyList<CaptionPreset>> EditCaptionPresetsAsync(
        Func<IReadOnlyList<CaptionPreset>, IReadOnlyList<CaptionPreset>?> edit, Func<CaptionDialogSetting, IReadOnlyList<CaptionPreset>, CaptionDialogSetting>? follow = null, CancellationToken ct = default);

    /// <summary>The old app's installations are not offered any more (#166).</summary>
    Task SaveOldInstallationsSettledAsync(CancellationToken ct = default);

    /// <summary>Sets the LoRA folder downloads go to; null removes the key, so the first enabled folder applies.</summary>
    Task SaveLoraDownloadFolderAsync(string? path, CancellationToken ct = default);

    /// <summary>Sets both subfolder ticks for downloaded LoRAs in one write.</summary>
    Task SaveLoraSortAsync(bool byBaseModel, bool byCategory, CancellationToken ct = default);

    /// <summary>
    /// Sets how many downloads run at the same time (#43). Throws ArgumentOutOfRangeException, before anything is written,
    /// for a number outside 1 to 4 (a load would read it as 2).
    /// </summary>
    Task SaveDownloadsAtOnceAsync(int count, CancellationToken ct = default);

    /// <summary>Sets the Civitai key as protected text; null removes the key.</summary>
    Task SaveCivitaiApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default);

    /// <summary>Sets the Hugging Face key as protected text; null removes the key.</summary>
    Task SaveHuggingfaceApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default);
}

public static class StudioPaths
{
    /// <summary>
    /// A folder for a test run of the app to keep everything in, so it never touches the user's own settings and library.
    /// A full path; anything else is ignored. Never set on a user's PC.
    /// </summary>
    public const string DataFolderVariable = "DIFFUSIONNEXUS_STUDIO_DATA";

    // First, so the properties below are initialized after it.
    private static readonly string Folder = FolderFor(Environment.GetEnvironmentVariable(DataFolderVariable));

    /// <summary>
    /// Studio runs with a data folder of its own (<see cref="DataFolderVariable"/> names a full path): a test run. It then never
    /// reads the owner's files from their usual places on a guess (the old app's waitlist, #47).
    /// </summary>
    public static bool HasOwnDataFolder { get; } = IsOwnDataFolder(Environment.GetEnvironmentVariable(DataFolderVariable));

    /// <summary>The rule <see cref="FolderFor"/> uses: a full path names a folder of its own; anything else is ignored.</summary>
    internal static bool IsOwnDataFolder(string? testFolder) =>
        !string.IsNullOrWhiteSpace(testFolder) && Path.IsPathFullyQualified(testFolder);

    internal static string FolderFor(string? testFolder) =>
        IsOwnDataFolder(testFolder)
            ? testFolder!
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiffusionNexus.Studio");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\settings.json</c>. Per app: the installer keeps its own.</summary>
    public static string SettingsFile { get; } = Path.Combine(Folder, "settings.json");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\studio.db</c>: Studio's own library database.</summary>
    public static string DatabaseFile { get; } = Path.Combine(Folder, "studio.db");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\cache\thumbnails</c>: the library's thumbnail files.</summary>
    public static string ThumbnailFolder { get; } = Path.Combine(Folder, "cache", "thumbnails");

    /// <summary><c>…\cache\datasets</c>: the small previews of dataset pictures. Safe to delete at any time.</summary>
    public static string DatasetPreviewFolder { get; } = Path.Combine(Folder, "cache", "datasets");

    /// <summary><c>…\cache\checks</c>: what the picture tagger saw in the pictures of datasets (#141). Safe to delete at any time.</summary>
    public static string CheckCacheFolder { get; } = Path.Combine(Folder, "cache", "checks");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\downloads.json</c>: the list of downloads (#43), beside the settings.</summary>
    public static string DownloadsFile { get; } = Path.Combine(Folder, "downloads.json");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\waitlist.json</c>: the waitlist for early-access LoRAs (#47), beside the settings.</summary>
    public static string WaitlistFile { get; } = Path.Combine(Folder, "waitlist.json");

    /// <summary>
    /// <c>%LocalAppData%\DiffusionNexus.Studio\Recipes</c>: the recipes of Civitai pictures (#48), one folder per picture in the
    /// old app's layout and format (<c>{id}\recipe.json</c> and the original). Never deleted by itself.
    /// </summary>
    public static string RecipesFolder { get; } = Path.Combine(Folder, "Recipes");

    /// <summary><c>…\cache\recipes</c>: the small pictures of the Recipes page's cards (#49). Safe to delete at any time.</summary>
    public static string RecipePreviewFolder { get; } = Path.Combine(Folder, "cache", "recipes");

    /// <summary><c>…\cache\civitai</c>: what Studio keeps of Civitai for a while (the list of base models, #44). Safe to delete.</summary>
    public static string CivitaiCacheFolder { get; } = Path.Combine(Folder, "cache", "civitai");

    /// <summary><c>…\cache\import</c>: ZIP files that are being added to a dataset, unpacked.</summary>
    public static string DatasetImportFolder { get; } = Path.Combine(Folder, "cache", "import");

    /// <summary>
    /// <c>…\models</c>: the files Studio's own tools work with (#82: the Gallery's tagger, in <c>tagger</c>), fetched once. No cache: nothing
    /// deletes them. Never one of the user's model folders.
    /// </summary>
    public static string ToolModelsFolder { get; } = Path.Combine(Folder, "models");

    /// <summary>
    /// Where a test run of the app proposes to install Studio's own ComfyUI (#117): below its data folder. Null on a user's PC, where the drive with the
    /// most free space is proposed.
    /// </summary>
    public static string? TestEngineFolder { get; } = HasOwnDataFolder ? Path.Combine(Folder, "DiffusionNexusEngine") : null;

    /// <summary>
    /// Where a test run of the app looks for the install history (#25): below its data folder. Null on a user's PC, where it is the one the installer
    /// writes, which is the Installer SDK's to know.
    /// </summary>
    public static string? TestInstallHistoryFolder { get; } = HasOwnDataFolder ? Path.Combine(Folder, "install-history") : null;

    /// <summary><c>…\cache\engine</c>: the pictures the engine is given to look at, small copies. Empty when no captions are being written.</summary>
    public static string EngineInputFolder { get; } = Path.Combine(Folder, "cache", "engine");

    /// <summary><c>…\catalog</c>: the catalog Studio brought along, unpacked. Never the one the installer and the old app share.</summary>
    public static string CatalogFolder { get; } = Path.Combine(Folder, "catalog");

    /// <summary><c>…\logs</c>: the Unified Console's files (#99), one per day. Only the running app writes there, never a resolved service.</summary>
    public static string LogsFolder { get; } = Path.Combine(Folder, "logs");

    /// <summary>What the programs write that Studio has started (#166), a file for each, from its last start on.</summary>
    public static string ProgramOutputFolder { get; } = Path.Combine(LogsFolder, "programs");

    /// <summary><c>…\installing</c>: a file for each program Studio is installing, until that has come to its end (#190).</summary>
    public static string PendingInstallsFolder { get; } = Path.Combine(Folder, "installing");
}
