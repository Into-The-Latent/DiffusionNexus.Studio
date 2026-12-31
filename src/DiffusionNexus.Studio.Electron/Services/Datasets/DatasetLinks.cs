using System.Globalization;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>The addresses of the dataset pages. A dataset's name may hold characters that mean something in an address ("#", "%").</summary>
public static class DatasetLinks
{
    public static string Page(string name) => "datasets/" + Uri.EscapeDataString(name);

    /// <param name="step">images, captions, check or train.</param>
    public static string Page(string name, int version, string step) =>
        string.Create(CultureInfo.InvariantCulture, $"{Page(name)}?v={version}&step={step}");
}
