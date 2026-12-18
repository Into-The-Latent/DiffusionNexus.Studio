using DiffusionNexus.Studio.Core;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>The sentence the panel shows for a failed job, one per <see cref="DownloadFailureKind"/>. The plan's copy, verbatim.</summary>
public static class DownloadFailure
{
    /// <summary>The space a drive must keep free beside a download: the plan's 200 MB.</summary>
    public const long Reserve = 200L * 1024 * 1024;

    /// <summary>The sentence for a kind that needs no numbers. <paramref name="detail"/> is <see cref="DownloadFailureKind.Other"/>'s reason.</summary>
    public static string Text(DownloadFailureKind kind, DownloadAuth auth, string? detail = null) => kind switch
    {
        DownloadFailureKind.NeedsKey => $"{Site(auth)} wants a key for this download. Add one in Settings.",
        // Hugging Face's own (#46): early access and memberships are Civitai's words.
        DownloadFailureKind.Refused when auth == DownloadAuth.HuggingFace =>
            "Hugging Face refused this download. The model may need you to accept its terms on its page.",
        DownloadFailureKind.Refused => $"{Site(auth)} refused this download. It may be in early access, paid, or need a membership.",
        DownloadFailureKind.Gone => "This file is no longer there.",
        DownloadFailureKind.Damaged => "The file arrived damaged and was removed. \"Try again\" downloads it again.",
        DownloadFailureKind.Other => $"The download failed: {detail ?? "for a reason nobody named."}",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind's sentence needs numbers or a folder."),
    };

    /// <param name="drive">"D:", as <see cref="DriveOf"/> names it; the sentence's own colon follows the letter.</param>
    public static string NoSpace(string drive, long needed, long free) =>
        $"Not enough room on {drive.TrimEnd(':')}: {SizeText.Of(needed)} needed, {SizeText.Of(free)} free.";

    public static string FolderUnusable(string folder) => $"The folder {folder} cannot be written to.";

    public static string Connection(long done) =>
        $"The connection broke off at {SizeText.Of(done)}. What is there is kept; \"Try again\" goes on from it.";

    /// <summary>The handler threw: the file is there all the same.</summary>
    public static string NotFinished(string reason) => $"The file is saved, but Studio could not finish with it: {reason}";

    /// <summary>
    /// "D:" for <c>D:\Loras</c>, the drive the folder really is on (a junction followed); the share for a network path; the
    /// folder itself when its drive cannot be found out.
    /// </summary>
    public static string DriveOf(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(DriveSpace.RealFolder(folder));
            return string.IsNullOrEmpty(root) ? folder : root.TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return folder;
        }
    }

    private static string Site(DownloadAuth auth) => auth == DownloadAuth.HuggingFace ? "Hugging Face" : "Civitai";
}
