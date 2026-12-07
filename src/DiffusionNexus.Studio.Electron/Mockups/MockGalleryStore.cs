using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Mockups;

// MOCKUP (slice 4). Sample generated images for the mock Gallery, in memory only. The real Gallery
// replaces this; nothing outside the Mockups folders may depend on it.

public sealed class MockGalleryImage(string name, DateOnly date, string prompt, double aspectRatio, int hue)
    : IViewerItem, IGenerationInfoItem, IFavoriteItem
{
    public string Name { get; } = name;

    public DateOnly Date { get; } = date;

    public string Prompt { get; } = prompt;

    /// <summary>Width / height: the Showcase layout keeps it.</summary>
    public double AspectRatio { get; } = aspectRatio;

    /// <summary>The colour of the placeholder picture: the mockup has no image files.</summary>
    public int Hue { get; } = hue;

    public bool Favorite { get; set; }

    public bool Nsfw { get; set; }

    /// <summary>How it was made (slice 5): shown in the image viewer's generation panel.</summary>
    public GenerationInfo Info { get; init; } = new(prompt, null, null, [], null, null, null);

    string IViewerItem.Key => Name;

    string IViewerItem.Title => Name;

    ViewerPicture IViewerItem.Picture => new(null, Hue);
}

/// <summary>60 sample images in mixed proportions: some favourites, five NSFW (so SFW mode visibly hides some).</summary>
public sealed class MockGalleryStore
{
    private static readonly double[] Ratios = [1.0, 0.75, 1.5, 0.667, 1.333, 1.778];

    private static readonly string[] Prompts =
    [
        "cyberpunk alley at night, neon signs, rain",
        "a fox spirit in a shrine courtyard, morning light",
        "ink painting of bamboo and a sleeping cat",
        "a giant walker crossing the desert, dust, cinematic",
        "portrait of a queen with a golden crown, red backdrop",
        "spaceship firing lasers over a burning plain",
        "macro shot of a spider on a yellow flower",
        "girl with a colourful umbrella in the rain",
    ];

    public MockGalleryStore()
    {
        var start = new DateOnly(2026, 12, 1);
        All = Enumerable.Range(0, 60).Select(i => new MockGalleryImage(
                $"ComfyUI_{i + 1:00000}_.png",
                start.AddDays(-(i / 8)),
                Prompts[i % Prompts.Length],
                Ratios[i % Ratios.Length],
                (i * 37) % 360)
            {
                Favorite = i % 7 == 0,
                Nsfw = i % 12 == 5,
                Info = SampleInfo(i, Prompts[i % Prompts.Length], Ratios[i % Ratios.Length]),
            })
            .ToList();
    }

    public IReadOnlyList<MockGalleryImage> All { get; }

    // Made-up generation data: two models in turn, a LoRA on every third picture, 1328 px long side.
    private static GenerationInfo SampleInfo(int i, string prompt, double ratio)
    {
        var (width, height) = ratio >= 1 ? (1328, (int)Math.Round(1328 / ratio)) : ((int)Math.Round(1328 * ratio), 1328);
        return new GenerationInfo(
            prompt,
            "blurry, low quality, watermark",
            i % 2 == 0 ? "Qwen-Image 2512" : "Flux.2 Dev",
            i % 3 == 0 ? ["CyberCity v2 (0.8)"] : [],
            48213 + i,
            width,
            height);
    }
}
