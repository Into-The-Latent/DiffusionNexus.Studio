using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>One picture or video of the gallery.</summary>
/// <param name="Media">
/// The file as the datasets' media parts take it (keys, previews, endpoint, thumb): they only ever knew "a file", their
/// names say "Dataset" for history.
/// </param>
/// <param name="CreatedUtc">When the file was created: the date the old app sorts and groups by.</param>
/// <param name="Root">The innermost gallery folder that holds it, as the settings spell it.</param>
public sealed record GalleryFile(DatasetMedia Media, DateTime CreatedUtc, string Root);

/// <summary>A <see cref="GalleryFavorites"/> file a look saw, as the folder's listing gave it: whether it has to be read again.</summary>
/// <param name="Folder">The folder it lies in, by the path its files are shown under.</param>
public sealed record GalleryFavoriteList(string Folder, long Length, DateTime LastWriteUtc);

/// <summary>What one look at the gallery folders found.</summary>
/// <param name="Files">Newest first, files of the same moment by path.</param>
/// <param name="NotReachable">The gallery folders that were not there, or could not be read, as the settings spell them.</param>
/// <param name="FoldersNotRead">How many folders inside the others could not be read: their pictures are missing in <paramref name="Files"/>.</param>
/// <param name="FavoriteLists">The favorites files beside them; none is read here.</param>
public sealed record GalleryRead(
    IReadOnlyList<GalleryFile> Files, int Pictures, int Videos, IReadOnlyList<string> NotReachable, int FoldersNotRead,
    IReadOnlyList<GalleryFavoriteList> FavoriteLists);
