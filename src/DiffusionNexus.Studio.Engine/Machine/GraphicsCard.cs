using System.Globalization;

namespace DiffusionNexus.Studio.Engine;

/// <summary>An NVIDIA card as its driver describes it.</summary>
/// <param name="Index">Its number for nvidia-smi and, in the order of the slots, for the engine.</param>
/// <param name="Compute">How new it is ("compute capability"): what the packages were built for.</param>
public sealed record GraphicsCard(int Index, string Name, long MemoryBytes, string Driver, Version Compute)
{
    /// <summary>As on the box: a card of 8 GB reports a little less.</summary>
    public int Gigabytes => (int)Math.Round(MemoryBytes / (double)(1L << 30));
}

/// <summary>What this PC has.</summary>
/// <param name="Others">The names of the cards that are not NVIDIA's.</param>
/// <param name="DriverMissing">Windows knows an NVIDIA card and its driver does not answer.</param>
public sealed record CardAnswer(IReadOnlyList<GraphicsCard> Nvidia, IReadOnlyList<string> Others, bool DriverMissing);

/// <summary>Whether the engine can work on this PC: the table "Which cards" of the design (#117).</summary>
/// <param name="Card">The one the engine would use, also when it is not enough. Null: there is none.</param>
/// <param name="Problem">The whole sentence for the page; null: it fits.</param>
/// <param name="ProblemInShort">The same for a line of the log: fixed words and numbers.</param>
public sealed record CardVerdict(GraphicsCard? Card, string? Problem, string? ProblemInShort)
{
    /// <summary>
    /// What the entry of the catalog needs: PyTorch 2.11.0 and the llama.cpp package for CUDA 13.0 hold no code for older cards than 7.5, and NVIDIA
    /// asks for driver 580 for CUDA 13. A test compares it with the entry that comes with Studio.
    /// </summary>
    internal const string Cuda = "13.0";
    internal const int Gigabytes = 8, Driver = 580;
    internal static readonly Version Compute = new(7, 5);

    public bool Fits => Problem is null;

    public static CardVerdict Of(CardAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        if (answer.Nvidia.Count > 0)
        {
            // The largest one that can do it; when none can, the largest one says why.
            var verdicts = answer.Nvidia.OrderByDescending(c => c.MemoryBytes).Select(Of).ToList();
            return verdicts.FirstOrDefault(v => v.Fits) ?? verdicts[0];
        }

        const string Newer = "The engine needs one from the GTX 16 or RTX 20 series or newer, with 8 GB of memory.";
        if (answer.DriverMissing)
        {
            return new CardVerdict(null, "This PC has an NVIDIA graphics card, but its driver does not answer. Install NVIDIA's driver first.",
                "the driver of the card does not answer");
        }

        return new CardVerdict(null,
            answer.Others.Count > 0
                ? $"This PC has the {string.Join(" and the ", answer.Others)}. The engine needs a graphics card from NVIDIA."
                : $"This PC has no NVIDIA graphics card. {Newer}",
            "no NVIDIA card");
    }

    private static CardVerdict Of(GraphicsCard card)
    {
        if (card.Compute < Compute)
        {
            return new CardVerdict(card, $"The {card.Name} is too old for the engine. It needs a card from the GTX 16 or RTX 20 series or newer.",
                "the card is too old");
        }

        if (card.Gigabytes < Gigabytes)
        {
            return new CardVerdict(card, $"The {card.Name} has {card.Gigabytes} GB of memory. The engine needs {Gigabytes} GB.",
                $"the card has {card.Gigabytes} GB, {Gigabytes} GB are needed");
        }

        return HasOldDriver(card)
            ? new CardVerdict(card, $"NVIDIA's driver has to be updated first: this PC has version {card.Driver}, the engine needs {Driver} or newer.",
                $"the driver is {card.Driver}, {Driver} is needed")
            : new CardVerdict(card, null, null);
    }

    internal static bool HasOldDriver(GraphicsCard card) => MajorOf(card.Driver) < Driver;

    // Unreadable: new enough. The test caption shows whether it is.
    private static int MajorOf(string driver) =>
        int.TryParse(driver.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ? major : int.MaxValue;
}
