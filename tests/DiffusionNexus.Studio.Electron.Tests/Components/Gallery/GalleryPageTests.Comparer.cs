using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services.Comparing;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>"Send To…" and "Comparer" on the page and in the viewer (#113).</summary>
public partial class GalleryPageTests
{
    private const string SendButton = ".sbar .ga-send .dest-btn";

    private ComparerSession Comparer => Services.GetRequiredService<ComparerSession>();

    private string Address => Services.GetRequiredService<NavigationManager>() is var navigation ? navigation.ToBaseRelativePath(navigation.Uri) : "";

    private static void SendToComparer(IRenderedComponent<IComponent> cut)
    {
        Press(cut, SendButton);
        Eventually(cut, () => cut.FindAll(".ga-send .dest-item").Should().ContainSingle().Which.TextContent.Should().Be("Comparer"));
        Press(cut, ".ga-send .dest-item");
    }

    private Task Compared(int pictures) => Wait.Until(() => Comparer.State.Before?.Pictures == pictures, "the comparer to read what was sent");

    [Fact]
    public async Task SendTo_TakesTheSelectedPictures_CountsTheVideos_AndOpensTheComparer()
    {
        var cut = RenderEight();
        cut.Find(SendButton).HasAttribute("disabled").Should().BeTrue("nothing is selected");
        cut.Find(SendButton).TextContent.Should().Be("Send To… ▾");
        SelectOnly(cut, "today.png", "old.png", "clip.mp4");

        SendToComparer(cut);

        Address.Should().Be("image-comparer");
        await Compared(2);
        Comparer.State.Pairs.Should().ContainSingle("two that are sent are always a pair");
        Comparer.State.Videos.Should().Be(1);
    }

    [Fact]
    public async Task SendTo_OnePicture_IsEnough()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png");

        SendToComparer(cut);

        await Wait.Until(() => Comparer.State.ShownBefore?.Media.Name == "today.png", "the picture");
    }

    [Fact]
    public void SendTo_IsOffForVideosAlone_AndSaysWhy()
    {
        var cut = RenderEight();
        SelectOnly(cut, "clip.mp4");

        cut.Find(SendButton).HasAttribute("disabled").Should().BeTrue();
        cut.Find(SendButton).GetAttribute("title").Should().Be("The Image Comparer takes pictures only.");
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task InSfwMode_WhatTheUserChoseToSee_IsNotBlurredAgain(bool isShown, int blurred)
    {
        var cut = RenderFiveInSfwMode();
        if (isShown) ClickShow(cut, "new.png");
        SelectOnly(cut, "sensitive.png", "new.png");

        SendToComparer(cut);

        await cut.InvokeAsync(Comparer.ShowAsync);
        await Wait.Until(() => Comparer.State is { NotAnswered: 0, Pairs.Count: 1 }, "the library's answer");
        Comparer.State.BlurredPairs.Should().Be(blurred);
    }

    // A file that changed after "Show" is another one, and nobody chose to see that.
    [Fact]
    public async Task IsUnblurred_IsAboutTheVeryFile()
    {
        var cut = RenderFiveInSfwMode();
        Session.IsUnblurred(Item("new.png")).Should().BeFalse();
        ClickShow(cut, "new.png");
        Session.IsUnblurred(Item("new.png")).Should().BeTrue();
        Session.IsUnblurred(Item("sensitive.png")).Should().BeFalse("it was never blurred");

        File.SetLastWriteTimeUtc(Item("new.png").Key, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await Refreshed(cut);

        Eventually(cut, () => Session.IsUnblurred(Item("new.png")).Should().BeFalse());
    }

    // ---------- in the viewer ----------

    private static void SendFrom(IRenderedComponent<ImageViewer> viewer)
    {
        Do(viewer, () => viewer.Find(".viewer-bar .dest-btn").Click());
        viewer.FindAll(".viewer-bar .dest-item").Select(i => i.TextContent).Should().Equal("Dataset", "Comparer");
        Do(viewer, () => viewer.FindAll(".viewer-bar .dest-item")[1].Click());
    }

    [Fact]
    public async Task FromTheViewer_ItsPictureIsSent()
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");

        SendFrom(viewer);

        Eventually(cut, () => Address.Should().Be("image-comparer"));
        await Wait.Until(() => Comparer.State.ShownBefore?.Media.Name == "today.png", "the picture");
        _shell.MainWindowFocused.Should().Be(0, "it is this window");
    }

    [Fact]
    public async Task FromTheViewer_AVideoChangesNothing_AndTheComparerSaysWhy()
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "clip.mp4");

        SendFrom(viewer);

        await Wait.Until(() => Comparer.State.Notice is not null, "the comparer's answer");
        Comparer.State.Notice.Should().Be("The comparer takes pictures only.");
        Comparer.State.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task FromAnUndockedViewer_TheMainWindowComesToTheFront()
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        Docked.Session!.Placement = ViewerPlacement.Undocked;

        SendFrom(viewer);

        await Wait.Until(() => _shell.MainWindowFocused == 1, "the main window");
    }
}
