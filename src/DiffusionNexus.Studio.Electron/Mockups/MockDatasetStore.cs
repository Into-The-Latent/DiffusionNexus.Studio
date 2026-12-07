using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Mockups;

// MOCKUP (slice 2). Sample data for the dataset pages, in memory only: nothing here reads or writes
// a disk. The real datasets replace this in a later slice; nothing outside the Mockups folders may
// depend on these types.

public enum MockImageFlag
{
    None,
    Blurry,
    Duplicate,

    /// <summary>Below 1024 px on its short side.</summary>
    Small
}

public sealed class MockImage(string name, MockImageFlag flag, int hue) : IViewerItem, ICaptionedItem, IRateableItem
{
    public string Name { get; } = name;

    public MockImageFlag Flag { get; } = flag;

    /// <summary>The colour of the placeholder tile: the mockup has no image files.</summary>
    public int Hue { get; } = hue;

    public string Caption { get; set; } = "";

    /// <summary>Ready / Trash, set from the selection bar (slice 4).</summary>
    public ImageRating Rating { get; set; }

    public MockImage Copy() => new(Name, Flag, Hue) { Caption = Caption, Rating = Rating };

    // What the image viewer needs (slice 5): a dataset picture has a caption and a rating.
    string IViewerItem.Key => Name;

    string IViewerItem.Title => Name;

    double IViewerItem.AspectRatio => 1.0;

    ViewerPicture IViewerItem.Picture => new(null, Hue);
}

public sealed class MockVersion(int number)
{
    public int Number { get; } = number;

    public bool Nsfw { get; set; }

    public List<MockImage> Images { get; } = [];
}

public sealed class MockDataset(string id, string name)
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public List<MockVersion> Versions { get; } = [];

    /// <summary>
    /// The whole dataset counts as NSFW when none of its versions is safe: SFW mode then hides it in
    /// the list and in search alike. The one definition both use.
    /// </summary>
    public bool IsNsfw => Versions.All(v => v.Nsfw);
}

/// <summary>Four sample datasets, one of them NSFW only. Registered as a singleton: changes last until the app closes.</summary>
public sealed class MockDatasetStore
{
    private static readonly string[] Hair = ["silver", "black", "pink", "blue"];
    private static readonly string[] Pose = ["standing", "sitting", "portrait", "full body", "looking back"];

    private readonly List<MockDataset> _datasets;

    public MockDatasetStore()
    {
        _datasets =
        [
            Seed("anime-girl", "Anime Girl", hue: 300, (1, 30, true), (2, 41, false), (3, 48, false)),
            Seed("product-shots", "Product Shots", hue: 30, (1, 24, false), (2, 36, false)),
            Seed("cyberpunk-city", "Cyberpunk City", hue: 190, (1, 52, false)),

            // Slice 3: a dataset with no safe version, so SFW mode visibly hides a whole dataset.
            Seed("studio-portraits", "Studio Portraits", hue: 20, (1, 30, true)),
        ];

        // Product photos from a phone: a few too small to train on, in the first version.
        foreach (var index in new[] { 3, 7, 11 })
        {
            var v1 = _datasets[1].Versions[0];
            var image = v1.Images[index];
            v1.Images[index] = new MockImage(image.Name, MockImageFlag.Small, image.Hue) { Caption = image.Caption, Rating = image.Rating };
        }
    }

    public IReadOnlyList<MockDataset> All => _datasets;

    public MockDataset? Find(string id) => _datasets.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// A new version after the highest, with copies of <paramref name="fromNumber"/>'s images and captions.
    /// It inherits the NSFW mark: content made from NSFW content is NSFW (the content-mode rule).
    /// </summary>
    public MockVersion AddVersion(string id, int fromNumber)
    {
        var dataset = Find(id) ?? throw new ArgumentException($"No dataset '{id}'.", nameof(id));
        var source = dataset.Versions.Single(v => v.Number == fromNumber);

        var added = new MockVersion(dataset.Versions.Max(v => v.Number) + 1) { Nsfw = source.Nsfw };
        added.Images.AddRange(source.Images.Select(i => i.Copy()));
        dataset.Versions.Add(added);
        return added;
    }

    public void ToggleNsfw(string id, int number)
    {
        var version = Find(id)?.Versions.Single(v => v.Number == number)
            ?? throw new ArgumentException($"No dataset '{id}'.", nameof(id));
        version.Nsfw = !version.Nsfw;
    }

    private static MockDataset Seed(string id, string name, int hue, params (int Number, int Count, bool Nsfw)[] versions)
    {
        var dataset = new MockDataset(id, name);
        var subject = name.ToLowerInvariant();

        foreach (var (number, count, nsfw) in versions)
        {
            var version = new MockVersion(number) { Nsfw = nsfw };
            for (var i = 0; i < count; i++)
            {
                // The same marks in every version, so the mockup's numbers hold: two blurry, one duplicate.
                var flag = i switch
                {
                    1 or 9 => MockImageFlag.Blurry,
                    4 => MockImageFlag.Duplicate,
                    _ => MockImageFlag.None
                };

                var image = new MockImage($"img_{i + 1:000}.png", flag, (hue + i * 23) % 360)
                {
                    // A few already rated, so the badges and the side panel's counts show from the start.
                    Rating = i switch { 0 or 2 or 3 => ImageRating.Ready, 5 => ImageRating.Trash, _ => ImageRating.None }
                };

                // About two thirds captioned, so the Train step has something to count.
                if (i < count * 2 / 3)
                {
                    image.Caption = $"{subject}, {Hair[i % Hair.Length]} hair, {Pose[i % Pose.Length]}";
                }

                version.Images.Add(image);
            }

            dataset.Versions.Add(version);
        }

        return dataset;
    }
}
