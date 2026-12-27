using Bunit;
using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Electron.Components.Comparing;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Comparing;

/// <summary>The two pictures of the Image Comparer (#113). Where they lie and how large they are is the script's work, and is seen in a real browser only.</summary>
public class CompareStageTests : BunitContext
{
    private readonly List<string> _keys = [];
    private readonly List<CompareFit> _fits = [];
    private int _unblurs;

    public CompareStageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private static StagePicture Picture(string name, (int, int)? size = null) => new($"media/{name}", name + ".png", "Portraits " + name[..2], size);

    private IRenderedComponent<CompareStage> RenderStage(
        StagePicture? before, StagePicture? after, bool isBlurred = false, CompareLayout layout = CompareLayout.Slider, CompareFit fit = CompareFit.Fit,
        IReadOnlyList<string>? ahead = null) =>
        Render<CompareStage>(p => p
            .Add(s => s.Before, before).Add(s => s.After, after).Add(s => s.IsBlurred, isBlurred).Add(s => s.Layout, layout).Add(s => s.Fit, fit)
            .Add(s => s.Ahead, ahead ?? []).Add(s => s.KeepAs, "comparer")
            .Add(s => s.OnKey, key => _keys.Add(key)).Add(s => s.FitChanged, f => _fits.Add(f)).Add(s => s.OnUnblur, () => _unblurs++)
            .Add(s => s.Start, "<b class='start'>start</b>").Add(s => s.End, "<b class='end'>end</b>")
            .AddChildContent("<p class='other'>Choose the other one.</p>"));

    private static void Load(IRenderedComponent<CompareStage> stage, string layer = ".cmp-layer.waiting")
    {
        foreach (var side in (string[])["before", "after"])
        {
            if (stage.FindAll($"{layer} .cmp-half.{side} img") is [var img]) img.TriggerEvent("onload", new ProgressEventArgs());
        }
    }

    private static string[] Names(IRenderedComponent<CompareStage> stage, string layer) =>
        [.. stage.FindAll($"{layer} .cmp-label b").Select(b => b.TextContent)];

    [Fact]
    public void APair_WaitsUntilBothAreLoaded_ThenIsShownWithItsNames()
    {
        var stage = RenderStage(Picture("V1", (1024, 1024)), Picture("V2", (2048, 2048)));
        stage.FindAll(".cmp-layer.shown").Should().BeEmpty();

        stage.Find(".cmp-half.before img").TriggerEvent("onload", new ProgressEventArgs());
        stage.FindAll(".cmp-layer.shown").Should().BeEmpty();
        stage.Find(".cmp-half.after img").TriggerEvent("onload", new ProgressEventArgs());

        stage.FindAll(".cmp-layer.waiting").Should().BeEmpty();
        Names(stage, ".cmp-layer.shown").Should().Equal("V1.png", "V2.png");
        stage.Find(".cmp-label.before").TextContent.Should().Contain("Before").And.Contain("Portraits V1").And.Contain("1024 × 1024");
        stage.Find(".cmp-label.after").TextContent.Should().Contain("After").And.Contain("Portraits V2").And.Contain("2048 × 2048");
        stage.FindAll(".cmp-half img").Should().OnlyContain(i => i.GetAttribute("draggable") == "false");
        stage.Find(".cmp-layer").GetAttribute("data-view").Should().Be("slider");
        stage.FindAll(".cmp-line").Should().ContainSingle();
    }

    [Fact]
    public void TheNextPair_ReplacesTheOldOne_WhenItIsLoaded()
    {
        var stage = RenderStage(Picture("V1a"), Picture("V2a"));
        Load(stage);

        stage.Render(p => p.Add(s => s.Before, Picture("V1b")).Add(s => s.After, Picture("V2b")));
        Names(stage, ".cmp-layer.shown").Should().Equal("V1a.png", "V2a.png");
        Load(stage);

        stage.FindAll(".cmp-layer").Should().ContainSingle();
        Names(stage, ".cmp-layer.shown").Should().Equal("V1b.png", "V2b.png");
    }

    [Fact]
    public void APairAskedForMeanwhile_TakesThePlaceOfTheOneThatWaits()
    {
        var stage = RenderStage(Picture("V1a"), Picture("V2a"));
        Load(stage);

        stage.Render(p => p.Add(s => s.Before, Picture("V1b")).Add(s => s.After, Picture("V2b")));
        stage.Render(p => p.Add(s => s.Before, Picture("V1c")).Add(s => s.After, Picture("V2c")));
        stage.FindAll(".cmp-layer.waiting").Should().ContainSingle();
        Names(stage, ".cmp-layer.waiting").Should().Equal("V1c.png", "V2c.png");

        // And back to the one that is still there: nothing waits any more.
        stage.Render(p => p.Add(s => s.Before, Picture("V1a")).Add(s => s.After, Picture("V2a")));
        stage.FindAll(".cmp-layer.waiting").Should().BeEmpty();
        Names(stage, ".cmp-layer.shown").Should().Equal("V1a.png", "V2a.png");
    }

    [Fact]
    public void AnotherNameOfThePairOnTheStage_IsShownAtOnce()
    {
        var stage = RenderStage(Picture("V1a"), Picture("V2a"));
        Load(stage);

        stage.Render(p => p.Add(s => s.After, Picture("V2a") with { Size = (64, 32), Place = "Moved" }));

        stage.Find(".cmp-label.after").TextContent.Should().Contain("Moved").And.Contain("64 × 32");
    }

    [Fact]
    public void OneThatCannotBeLoaded_SaysSoInItsHalf_AndDoesNotBlock()
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"));

        stage.Find(".cmp-half.before img").TriggerEvent("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());
        stage.Find(".cmp-half.after img").TriggerEvent("onload", new ProgressEventArgs());

        stage.Find(".cmp-layer.shown .cmp-half.before").TextContent.Should().Contain(ViewerWords.CannotBeShown);
        stage.FindAll(".cmp-layer.shown .cmp-half.after img").Should().ContainSingle();
        Names(stage, ".cmp-layer.shown").Should().Equal("V1.png", "V2.png");
    }

    [Theory]
    [InlineData(2040, 2000, true)]
    [InlineData(2010, 2000, false)]
    [InlineData(1000, 1000, false)]
    [InlineData(1000, 1020, true)]
    public void DifferentProportions_AreSaid(int width, int height, bool isSaid)
    {
        var stage = RenderStage(Picture("V1", (1000, 1000)), Picture("V2", (width, height)));
        Load(stage);

        stage.FindAll(".cmp-proportions").Should().HaveCount(isSaid ? 1 : 0);
        if (isSaid) stage.Find(".cmp-proportions").TextContent.Trim().Should().Be("Different proportions: the smaller picture is centred in the larger one.");
    }

    [Fact]
    public void ABlurredPair_HasACoverAndAButton_AndNothingIsLoadedAhead()
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"), isBlurred: true, ahead: ["media/next"]);
        Load(stage);

        stage.Find(".cmp-layer.shown").HasAttribute("data-blurred").Should().BeTrue();
        stage.FindAll(".cmp-layer.shown .cmp-blur").Should().HaveCount(2);
        stage.Find(".cmp-cover").TextContent.Should().Contain("nobody has checked");
        stage.FindAll(".cmp-ahead").Should().BeEmpty();
        stage.FindAll(".cmp-fit button, .cmp-reset").Should().OnlyContain(b => b.HasAttribute("disabled"));

        stage.Find(".cmp-show").Click();
        _unblurs.Should().Be(1);
        stage.Render(p => p.Add(s => s.IsBlurred, false));
        stage.FindAll(".cmp-blur, .cmp-cover").Should().BeEmpty();
        stage.Find(".cmp-layer.shown").HasAttribute("data-blurred").Should().BeFalse();
        stage.FindAll(".cmp-ahead").Should().ContainSingle();
    }

    [Fact]
    public void ABlurredPairAfterAClearOne_IsNeverDrawnWithoutItsBlur()
    {
        var stage = RenderStage(Picture("V1a"), Picture("V2a"));
        Load(stage);

        stage.Render(p => p.Add(s => s.Before, Picture("V1b")).Add(s => s.After, Picture("V2b")).Add(s => s.IsBlurred, true));

        stage.FindAll(".cmp-layer.waiting .cmp-blur").Should().HaveCount(2);
        stage.FindAll(".cmp-layer.shown .cmp-blur").Should().BeEmpty();
    }

    [Theory]
    [InlineData(CompareFit.Fit, "Fit", "fit")]
    [InlineData(CompareFit.Fill, "Fill", "fill")]
    [InlineData(CompareFit.One, "1:1", "one")]
    public void TheThreeFits(CompareFit fit, string text, string value)
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"), fit: fit);
        Load(stage);

        stage.Find(".cmp-stage").GetAttribute("data-fit").Should().Be(value);
        stage.Find(".cmp-fit .on").TextContent.Should().Be(text);
        stage.FindAll(".cmp-fit button").Single(b => b.TextContent == text).Click();
        _fits.Should().Equal(fit);
    }

    [Fact]
    public void SideBySide_HasNoSlider()
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"), layout: CompareLayout.SideBySide);
        Load(stage);

        stage.Find(".cmp-layer").GetAttribute("data-view").Should().Be("side");
        stage.FindAll(".cmp-line").Should().BeEmpty();
        stage.FindAll(".cmp-split").Should().ContainSingle();
    }

    [Fact]
    public void Reset_IsFitAgain_AndTheScriptForgetsZoomPlaceAndSlider()
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"), fit: CompareFit.One);
        Load(stage);

        stage.Find(".cmp-reset").Click();

        JSInterop.VerifyInvoke("dnShell.compareReset");
        _fits.Should().Equal(CompareFit.Fit);
    }

    [Fact]
    public async Task TheScriptsKeys_ReachThePage_AndNullIsReset()
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"), fit: CompareFit.Fill);
        Load(stage);

        foreach (var key in (string[])["ArrowRight", "x", "0"]) await stage.InvokeAsync(() => stage.Instance.Key(key));

        _keys.Should().Equal("ArrowRight", "x");
        _fits.Should().Equal(CompareFit.Fit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnePictureAlone_StandsOnItsSide_AndTheOtherHalfSaysWhatToDo(bool isBefore)
    {
        var stage = RenderStage(isBefore ? Picture("V1") : null, isBefore ? null : Picture("V1"));
        Load(stage);

        stage.Find(".cmp-layer.shown").GetAttribute("data-view").Should().Be("side");
        stage.FindAll(".cmp-label").Should().ContainSingle().Which.ClassList.Should().Contain(isBefore ? "before" : "after");
        stage.Find($".cmp-rest.{(isBefore ? "after" : "before")} .other").TextContent.Should().Be("Choose the other one.");
    }

    [Fact]
    public void WithoutAPicture_TheStageIsThePages()
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"));
        Load(stage);
        stage.FindAll(".cmp-rest").Should().BeEmpty();

        stage.Render(p => p.Add(s => s.Before, null).Add(s => s.After, null));

        stage.FindAll(".cmp-layer").Should().BeEmpty();
        stage.Find(".cmp-rest .other").Should().NotBeNull();
        stage.FindAll(".start, .end").Should().HaveCount(2);
    }

    // The zoom stays for the next pair of a set, not for what is opened after the comparer was cleared.
    [Fact]
    public void Emptied_ItStartsWithoutTheOldZoom()
    {
        var stage = RenderStage(Picture("V1"), Picture("V2"));
        Load(stage);
        stage.Render(p => p.Add(s => s.Before, Picture("V3")).Add(s => s.After, Picture("V4")));
        Load(stage);
        JSInterop.VerifyNotInvoke("dnShell.compareReset");

        stage.Render(p => p.Add(s => s.Before, null).Add(s => s.After, null));
        stage.Render();

        JSInterop.VerifyInvoke("dnShell.compareReset", 1);
        _fits.Should().BeEmpty("the fit is a choice of its own");
    }

    [Fact]
    public void InTheStaticPrerender_NothingIsDrawn()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var stage = RenderStage(Picture("V1"), Picture("V2"));

        stage.FindAll("img").Should().BeEmpty();
        stage.Markup.Should().NotContain("V1.png");
    }

    // The mode was switched in another window, and this one's browser side is gone without a word: the call ends after a minute, cancelled.
    [Fact]
    public async Task Dispose_WithoutABrowserThatAnswers_IsNoError()
    {
        JSInterop.SetupVoid("dnShell.uncompareStage", _ => true).SetCanceled();
        var stage = RenderStage(Picture("V1"), Picture("V2"));

        await FluentActions.Awaiting(() => stage.Instance.DisposeAsync().AsTask()).Should().NotThrowAsync();
    }

    [Fact]
    public async Task Dispose_LetsGoOfTheStage()
    {
        RenderStage(Picture("V1"), Picture("V2"));
        JSInterop.VerifyInvoke("dnShell.compareStage");

        await DisposeComponentsAsync();

        JSInterop.VerifyInvoke("dnShell.uncompareStage");
    }
}
