using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Comparing;

/// <summary>The Image Comparer's sentences (#113).</summary>
internal static class ComparerWords
{
    public const string NothingInFolderText = "No pictures in this folder.";
    public const string NothingInVersionText = "No pictures in this version.";
    public const string NothingInDatasetText = "No pictures in this dataset.";
    public const string NothingDroppedText = "No pictures in what was dropped.";
    public const string OnlyPicturesText = "The comparer takes pictures only.";
    public const string NotForVideosText = "The Image Comparer takes pictures only.";
    public const string SentAreGoneText = "These pictures are not there any more.";
    public const string FolderNotReadText = "This folder cannot be read.";
    public const string VersionNotReadText = "This version cannot be read.";
    private const string OtherPlaceText = "Choose where the other picture comes from.";
    public const string LastLookText = "A folder cannot be read right now: its pictures are those of the last look.";

    /// <summary>"48 pairs", "No pairs".</summary>
    public static string CountText(int pairs) => pairs == 0 ? "No pairs" : Pairs(pairs);

    /// <summary>"5 pairs and 2 pictures hidden by SFW mode"; null when nothing is.</summary>
    public static string? HiddenText(int pairs, int pictures) => Both(pairs, pictures) is { } both ? $"{both} hidden by SFW mode" : null;

    /// <summary>"3 pairs are blurred: nobody has checked them for NSFW yet."; null when none is.</summary>
    public static string? BlurredText(int pairs, int pictures)
    {
        var isOne = pairs + pictures == 1;
        return Both(pairs, pictures) is { } both
            ? $"{both} {(isOne ? "is" : "are")} blurred: nobody has checked {(isOne ? "it" : "them")} for NSFW yet."
            : null;
    }

    /// <summary>"2 videos left out"; null when there are none.</summary>
    public static string? VideosText(int videos) => videos == 0 ? null : $"{LibraryText.Count(videos, "video", "videos")} left out";

    /// <summary>"2 files cannot be found or read"; null when all were.</summary>
    public static string? NotReadText(int files) => files == 0 ? null : $"{LibraryText.Count(files, "file", "files")} cannot be found or read";

    /// <summary>Why pictures are missing while the library has not answered.</summary>
    public static string NotAnsweredText(GalleryKnowledgeState knowledge)
    {
        ArgumentNullException.ThrowIfNull(knowledge);

        const string until = "Until then SFW mode cannot tell which pictures are NSFW.";
        const string so = "so SFW mode cannot tell which pictures are NSFW";
        var why = knowledge.Reason is { Length: > 0 } reason ? $": {reason}" : ".";
        return knowledge.Status switch
        {
            GalleryKnowledgeStatus.Opening => $"Studio's library is still opening. {until}",
            GalleryKnowledgeStatus.Unavailable => $"Studio's library could not be opened, {so}{why}",
            GalleryKnowledgeStatus.Unreadable => $"Studio's library could not be read, {so}{why}",
            _ => $"Studio's library is being read. {until}"
        };
    }

    /// <summary>What the stage says in the place of a picture it does not have.</summary>
    /// <param name="bar">Only the bar that is shown has a row below to choose from.</param>
    public static string MissingText(ComparerState state, CompareBar bar)
    {
        ArgumentNullException.ThrowIfNull(state);

        var isOneOpen = state.Before is null || state.After is null;
        if ((state.ShownBefore ?? state.ShownAfter) is null)
        {
            return state.NotAnswered > 0 ? NotAnsweredText(state.Knowledge)
                : state.HiddenPairs + state.HiddenPictures > 0 ? HiddenStageText(state, bar)
                : isOneOpen ? OtherPlaceText
                : "There are no pictures here any more.";
        }

        return isOneOpen ? OtherPlaceText
            : state.Pictures == 1 ? "This is the only picture here. Choose another place for Before or After."
            : !state.ShowsAll ? "Choose the other picture under \"All pictures\"."
            : bar == CompareBar.Shown ? "Choose the other picture in the row below."
            : $"Choose the other picture {WhereText(bar)}.";
    }

    // Pictures without a partner may be left while every pair is hidden.
    private static string HiddenStageText(ComparerState state, CompareBar bar) =>
        state.Pictures == 0 ? "SFW mode hides all of these pictures."
        : !state.ShowsAll ? "SFW mode hides all of these pairs. The other pictures are under \"All pictures\"."
        : bar == CompareBar.Shown ? "SFW mode hides all of these pairs. Choose from the pictures below."
        : $"SFW mode hides all of these pairs. The other pictures are {WhereText(bar)}.";

    /// <summary>Why "All pictures" is open by itself; null when it is not, or when there are no two pictures to choose.</summary>
    /// <param name="bar">Only the bar that is shown has rows to click in.</param>
    public static string? NoPairsText(ComparerState state, CompareBar bar)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state is not { HasPairs: false, Before: not null, After: not null, Pictures: > 1 } ? null
            : bar == CompareBar.Shown ? "No two names belong together: click a picture in each row to compare the two."
            : $"No two names belong together: choose the two pictures {WhereText(bar)}.";
    }

    // Where the pictures to choose from are, while the bar is away.
    private static string WhereText(CompareBar bar) => bar == CompareBar.AutoHide ? "in the bar at the lower edge" : "under \"Show bar\"";

    /// <summary>What stands between the two arrows: "Pair 12 of 48".</summary>
    /// <param name="index">The pair's place in the strip; -1 when it is not in it.</param>
    /// <param name="listed">How many pairs the strip has.</param>
    /// <param name="pairs">How many there are without the search.</param>
    public static string PositionText(int index, int listed, int pairs, bool isPair, bool isOnStage) =>
        index >= 0 ? $"Pair {LibraryText.Number(index + 1)} of {LibraryText.Number(listed)}"
        : !isOnStage ? "No pair"
        : isPair && listed < pairs ? "Not in this search"
        : "Chosen by hand";

    private static string? Both(int pairs, int pictures) => (pairs, pictures) switch
    {
        (0, 0) => null,
        (_, 0) => Pairs(pairs),
        (0, _) => Pictures(pictures),
        _ => $"{Pairs(pairs)} and {Pictures(pictures)}"
    };

    private static string Pairs(int count) => LibraryText.Count(count, "pair", "pairs");

    internal static string Pictures(int count) => LibraryText.Count(count, "picture", "pictures");
}
