using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

namespace DiffusionNexus.Studio.Electron.Components.Pages.Datasets;

/// <summary>The numbers of the dataset pages in words, the same everywhere.</summary>
internal static class DatasetText
{
    public static string Datasets(int n) => LibraryText.Count(n, "dataset", "datasets");

    public static string Versions(int n) => LibraryText.Count(n, "version", "versions");

    public static string Pictures(int n) => LibraryText.Count(n, "picture", "pictures");

    public static string Videos(int n) => LibraryText.Count(n, "video", "videos");

    public static string Captions(int n) => LibraryText.Count(n, "caption", "captions");

    public static string Runs(int n) => LibraryText.Count(n, "training run", "training runs");

    /// <summary>"2 pictures", "1 video", "2 pictures and 1 video".</summary>
    public static string Media(IReadOnlyCollection<DatasetItem> items)
    {
        var videos = items.Count(i => i.Media.IsVideo);
        var pictures = items.Count - videos;
        return videos == 0 ? Pictures(pictures) : pictures == 0 ? Videos(videos) : $"{Pictures(pictures)} and {Videos(videos)}";
    }

    /// <summary>"4 pictures · 1 video · 1 caption": videos only when there are some.</summary>
    public static string Contents(IReadOnlyCollection<DatasetVersion> versions)
    {
        var videos = versions.Sum(v => v.Videos);
        return Pictures(versions.Sum(v => v.Pictures)) + (videos > 0 ? $" · {Videos(videos)}" : "")
               + $" · {Captions(versions.Sum(v => v.Captioned))}";
    }

    /// <summary>"V1", "V1 and V2", "V1, V2 and V3".</summary>
    public static string Names(IEnumerable<int> versions)
    {
        var names = versions.Order().Select(v => $"V{v}").ToList();
        return names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names[..^1])} and {names[^1]}";
    }

    /// <summary>What a deletion did. What is in the Recycle Bin can be taken back and the rest cannot: they are told apart.</summary>
    public static string Deleted(string? inTheBin, string? forGood) => (inTheBin, forGood) switch
    {
        (null, null) => "Nothing was deleted.",
        (null, _) => $"{forGood} deleted for good.",
        (_, null) => $"{inTheBin} moved to the Recycle Bin.",
        _ => $"{inTheBin} moved to the Recycle Bin, {forGood} deleted for good."
    };
}
