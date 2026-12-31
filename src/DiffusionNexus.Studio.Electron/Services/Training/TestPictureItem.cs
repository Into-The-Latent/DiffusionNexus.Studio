using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>A test picture of a training (#153), as its table and the viewer share it. The instance stays the same from one look at the folder to the next while the file does.</summary>
/// <param name="prompt">What it was made from; empty: not known.</param>
public sealed class TestPictureItem(DatasetMedia media, int step, string prompt, DatasetMediaKeys keys, DatasetPreviews previews) : IViewerItem, IGenerationInfoItem
{
    public DatasetMedia Media => media;

    public string Prompt => prompt;

    public string Key => media.Name;

    public string Title => prompt.Length == 0 ? StepName(step) : $"{StepName(step)} · {prompt}";

    /// <summary>Read from the file when the viewer asks.</summary>
    public double AspectRatio => previews.Dimensions(media) is { Height: > 0 } size ? (double)size.Width / size.Height : 1;

    public ViewerPicture Picture => new(keys.Url(media, MediaSize.Full), null);

    /// <summary>The title is cut when it is long, and this is not.</summary>
    public GenerationInfo? Info { get; } = prompt.Length == 0 ? null : new GenerationInfo(prompt, null, null, [], null, null, null);

    /// <summary>Step 0 is the model as it was.</summary>
    public static string StepName(int step) => step == 0 ? "Before" : TrainedLoras.VersionName(step);

    /// <summary>Null: it is gone, or cannot be asked for right now.</summary>
    public static DatasetMedia? MediaOf(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? new DatasetMedia(file.Name, file.FullName, IsVideo: false, file.Length, file.LastWriteTimeUtc, null) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
