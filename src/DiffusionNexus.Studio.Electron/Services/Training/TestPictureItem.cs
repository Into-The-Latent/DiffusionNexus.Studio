using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>A test picture of a training (#153), as its table and the viewer share it. The instance stays the same from one look at the folder to the next while the file does.</summary>
/// <param name="row">The number of its prompt, from 0.</param>
/// <param name="training">Where pictures of several stand together, whose it is.</param>
public sealed class TestPictureItem(DatasetMedia media, int step, int row, DatasetMediaKeys keys, DatasetPreviews previews, string? training = null) : IViewerItem, IGenerationInfoItem
{
    public DatasetMedia Media => media;

    public int Row => row;

    public int Step => step;

    /// <summary>What it was made from; empty: not known.</summary>
    public string Prompt { get; private set; } = "";

    public string Key => training is null ? media.Name : media.Path;

    public string Title => string.Join(" · ", new[] { training, StepName(step), Prompt }.Where(t => !string.IsNullOrEmpty(t)));

    /// <summary>Read from the file when the viewer asks.</summary>
    public double AspectRatio => previews.Dimensions(media) is { Height: > 0 } size ? (double)size.Width / size.Height : 1;

    public ViewerPicture Picture => new(keys.Url(media, MediaSize.Full), null);

    /// <summary>The title is cut when it is long, and this is not.</summary>
    public GenerationInfo? Info { get; private set; }

    /// <summary>The prompt is AI-Toolkit's to tell, which may answer later than the folder. True: it is another one.</summary>
    public bool Name(string prompt)
    {
        if (prompt == Prompt) return false;

        (Prompt, Info) = (prompt, prompt.Length == 0 ? null : new GenerationInfo(prompt, null, null, [], null, null, null));
        return true;
    }

    /// <summary>AI-Toolkit puts the trigger word in its place when it makes the picture.</summary>
    public static string AsMade(string prompt, string trigger)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return (string.IsNullOrEmpty(trigger) ? prompt : prompt.Replace("[trigger]", trigger, StringComparison.Ordinal).Replace("[name]", trigger, StringComparison.Ordinal)).Trim();
    }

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
