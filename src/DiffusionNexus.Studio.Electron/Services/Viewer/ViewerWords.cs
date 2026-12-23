namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>What is said of a blurred picture, the same on its tile and in the viewer (#89), and of one that cannot be shown.</summary>
internal static class ViewerWords
{
    /// <summary>In place of how a blurred picture was made: its prompt would say what the blur hides.</summary>
    internal const string HiddenWhileBlurred = "Hidden while the picture is blurred.";

    /// <summary>The address of a picture is for the file as it was listed: when that is not there any more it finds nothing.</summary>
    internal const string CannotBeShown = "This picture cannot be shown right now: its file has changed or is gone.";

    internal static string WhyBlurred(bool isVideo) => $"Blurred in SFW mode: nobody has checked this {(isVideo ? "video" : "picture")} for NSFW yet.";
}
