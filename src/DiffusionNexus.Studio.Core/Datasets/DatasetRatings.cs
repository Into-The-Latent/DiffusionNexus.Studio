using System.Text.Json;
using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// The ratings of a version's pictures: <c>.ratings.json</c> in its folder, by file name. The rules are the old app's
/// (<c>ImageRatingStore</c>), because both apps write the file:
/// <list type="bullet">
/// <item>Once the file is there, it alone decides.</item>
/// <item>Without it, the older <c>picture.rating</c> files count. The first change of a rating converts the folder.</item>
/// <item>A damaged file means "no ratings" and is set aside on the next change; one that cannot be read is never replaced.</item>
/// </list>
/// </summary>
public static class DatasetRatings
{
    internal const string FileName = ".ratings.json";
    internal const string OldExtension = ".rating";

    private const string ReadyWord = "Approved";
    private const string TrashWord = "Rejected";

    internal enum FileState
    {
        Missing,
        Valid,
        Damaged,
        Unreadable
    }

    internal sealed record Loaded(FileState State, IReadOnlyDictionary<string, ImageRating> Ratings, string? Error = null);

    internal static Loaded Load(string versionFolder)
    {
        var none = new Dictionary<string, ImageRating>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(versionFolder, FileName);
        if (!File.Exists(path)) return new Loaded(FileState.Missing, none);

        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("ratings", out var ratings)
                || ratings.ValueKind != JsonValueKind.Object)
            {
                return new Loaded(FileState.Damaged, none);
            }

            foreach (var entry in ratings.EnumerateObject())
            {
                if (entry.Value.ValueKind == JsonValueKind.String && Parse(entry.Value.GetString()) is { } rating)
                    none[entry.Name] = rating;
            }

            return new Loaded(FileState.Valid, none);
        }
        catch (JsonException)
        {
            return new Loaded(FileState.Damaged, none);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Loaded(FileState.Unreadable, none, $"The ratings of this version cannot be read: {ex.Message}");
        }
    }

    /// <summary>The rating in a picture's older file; None when there is none or it cannot be read.</summary>
    internal static ImageRating ReadOld(string mediaPath)
    {
        try
        {
            var path = Path.ChangeExtension(mediaPath, OldExtension);
            return File.Exists(path) ? Parse(File.ReadAllText(path)) ?? ImageRating.None : ImageRating.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ImageRating.None;
        }
    }

    internal static ImageRating? Parse(string? word) => word?.Trim().ToUpperInvariant() switch
    {
        "APPROVED" => ImageRating.Ready,
        "REJECTED" => ImageRating.Trash,
        _ => null
    };

    internal static string Word(ImageRating rating) => rating == ImageRating.Ready ? ReadyWord : TrashWord;
}
