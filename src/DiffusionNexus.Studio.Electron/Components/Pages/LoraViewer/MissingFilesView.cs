using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

/// <summary>
/// What the missing-files list shows in a content mode, and the one number both library pages show for it (the LoRA
/// Viewer's note, the missing-files page's heading and "Remove all N"). Owner's rule: the same unit and scope everywhere,
/// and a count is the length of the list it stands for. "Missing" is a file flagged missing, on a drive that is
/// connected, and visible in the mode. A row on a drive that is not connected counts only in its own note; a row SFW
/// hides only in "N hidden by SFW mode".
/// </summary>
/// <param name="Visible">The rows the mode shows, those on a drive that is not connected included.</param>
/// <param name="Removable">The IDs of the visible rows on a connected drive: what "Remove all" removes.</param>
/// <param name="HiddenCount">The rows SFW hides.</param>
internal sealed record MissingFilesView(IReadOnlyList<MissingFile> Visible, IReadOnlyList<int> Removable, int HiddenCount)
{
    /// <summary>The one number: the visible rows on a connected drive.</summary>
    public int Count => Removable.Count;

    /// <summary>The visible rows on a drive that is not connected: their own note.</summary>
    public int Unreachable => Visible.Count - Removable.Count;

    public static MissingFilesView Of(IReadOnlyList<MissingFile> files, ContentMode mode)
    {
        ArgumentNullException.ThrowIfNull(files);

        var visible = ContentRules.Filter(files, f => f.IsNsfw, mode);
        return new MissingFilesView(
            visible.Items,
            [.. visible.Items.Where(f => !f.OnUnreachableDrive).Select(f => f.FileId)],
            visible.HiddenCount);
    }
}
