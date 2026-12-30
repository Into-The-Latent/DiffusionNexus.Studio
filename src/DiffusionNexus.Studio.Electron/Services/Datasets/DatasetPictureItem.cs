using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>
/// One picture or video of the open version, as the grid, the captions and the viewer share it. The instance stays the
/// same from one look at the folder to the next while the file does, so it stays selected and keeps its undo steps.
/// </summary>
public sealed class DatasetPictureItem : IViewerItem, ICaptionedItem, IRateableItem, IDeletableItem
{
    private readonly DatasetMediaKeys _keys;
    private readonly DatasetPreviews _previews;

    public DatasetPictureItem(DatasetItem item, DatasetMediaKeys keys, DatasetPreviews previews)
    {
        ArgumentNullException.ThrowIfNull(item);

        _keys = keys;
        _previews = previews;
        Media = item.Media;
        Caption = new CaptionHistory(item.Caption);
        SavedCaption = item.Caption;
        Rating = SavedRating = item.Rating;
        CaptionNote = item.CaptionError is { } error ? new CaptionNote(error, Failed: false) : null;
        IsCaptionUnreadable = item.CaptionError is not null;
    }

    public DatasetMedia Media { get; }

    public string Key => Media.Name;

    public string Title => Media.Name;

    /// <summary>Read from the file when the viewer asks, not for every picture of the version.</summary>
    public double AspectRatio => _previews.Dimensions(Media) is { Height: > 0 } size ? (double)size.Width / size.Height : Media.IsVideo ? 16.0 / 9 : 1;

    /// <summary>A video the window cannot play has no address: the viewer says so.</summary>
    public ViewerPicture Picture => new(
        Media.IsVideo && !DatasetMediaEndpoint.IsPlayable(Media.Name) ? null : _keys.Url(Media, MediaSize.Full), null, Media.IsVideo);

    /// <summary>What shows. It is on disk once <see cref="SavedRating"/> is the same.</summary>
    public ImageRating Rating { get; set; }

    public ImageRating SavedRating { get; set; }

    public CaptionHistory Caption { get; private set; }

    /// <summary>What the caption file holds as far as this page knows: the next save expects to find it there.</summary>
    public string SavedCaption { get; private set; }

    public CaptionNote? CaptionNote { get; private set; }

    /// <summary>The caption file could not be read yet, so <see cref="SavedCaption"/> says nothing: the picture may well have one.</summary>
    public bool IsCaptionUnreadable { get; private set; }

    /// <summary>Kept by the page that shows the engine's run (#117).</summary>
    public CaptionMark? CaptionMark { get; set; }

    /// <summary>Whom to tell that the cursor is in the caption of a file.</summary>
    public Func<string, IDisposable>? Typing { get; init; }

    public IDisposable? StartTyping() => Typing?.Invoke(Media.Path);

    public bool HasCaption => !string.IsNullOrWhiteSpace(SavedCaption);

    /// <summary>The folder was looked at again and the file is still the same.</summary>
    /// <param name="ratingsRead">False: the ratings could not be read, so what is known of them stays.</param>
    public void Refresh(DatasetItem fresh, bool ratingsRead)
    {
        ArgumentNullException.ThrowIfNull(fresh);

        if (ratingsRead) Rating = SavedRating = fresh.Rating;

        RefreshCaption(fresh);
    }

    // A text that could not be saved yet stays; its next save finds out what is in the file now.
    private void RefreshCaption(DatasetItem fresh)
    {
        if (fresh.CaptionError is not null) return;

        if ((fresh.Caption != SavedCaption || IsCaptionUnreadable) && !HasUnsavedCaption) TakeCaption(fresh.Caption);
        IsCaptionUnreadable = false;
    }

    /// <summary>The text on the screen is not in the file: it could not be saved, or the save is under way.</summary>
    public bool HasUnsavedCaption => Caption.Text != SavedCaption;

    /// <summary>
    /// The picture was changed outside and this item takes the place of the one before. The caption is the same file: its
    /// undo steps stay, and so does a text that could not be saved.
    /// </summary>
    public void TakeCaptionOver(DatasetPictureItem before, DatasetItem fresh)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(fresh);

        (Caption, SavedCaption, CaptionNote, IsCaptionUnreadable) = (before.Caption, before.SavedCaption, before.CaptionNote, before.IsCaptionUnreadable);
        RefreshCaption(fresh);
    }

    /// <summary>The caption file holds another text now: another program, or the picture that shares it.</summary>
    public void TakeCaption(string text)
    {
        Caption.Commit(text);
        SavedCaption = text;
        CaptionNote = null;
        IsCaptionUnreadable = false;
    }

    /// <summary>
    /// The picture that shares the caption file was saved, or the engine wrote it (#117). A text that is not saved yet stays, and its
    /// save knows what is in the file now.
    /// </summary>
    public void SharedCaptionSaved(string text)
    {
        if (HasUnsavedCaption) SavedCaption = text;
        else TakeCaption(text);
        IsCaptionUnreadable = false;
    }

    /// <param name="replaced">The text of somebody else the save replaced; null when there was none.</param>
    public void CaptionSaved(string text, string? replaced)
    {
        SavedCaption = text;
        CaptionNote = null;
        IsCaptionUnreadable = false;
        if (replaced is null) return;

        Caption.PutBehind(replaced);
        CaptionNote = new CaptionNote("Saved. The file had been changed by another program: Undo brings that text back.", Failed: false);
    }

    public void CaptionNotSaved(string why) => CaptionNote = new CaptionNote(why, Failed: true);
}
