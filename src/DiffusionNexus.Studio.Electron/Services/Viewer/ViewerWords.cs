namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>What is said of a blurred picture, the same on its tile and in the viewer (#89).</summary>
internal static class ViewerWords
{
    /// <summary>In place of how a blurred picture was made: its prompt would say what the blur hides.</summary>
    internal const string HiddenWhileBlurred = "Hidden while the picture is blurred.";

    internal static string WhyBlurred(bool isVideo) => $"Blurred in SFW mode: nobody has checked this {(isVideo ? "video" : "picture")} for NSFW yet.";
}
