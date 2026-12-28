using Bunit;
using DiffusionNexus.Studio.Electron.Components.Engine;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Engine;

/// <summary>What the Captions step's side panel begins with (#117): one thing at a time, by what the engine is.</summary>
public class CaptionEngineBlockTests : EngineContext
{
    private int _asked;

    private IRenderedComponent<CaptionEngineBlock> Block(EngineState state, bool hasPictures = true, bool isHere = false)
    {
        TheEngine.Current = state;
        return Render<CaptionEngineBlock>(p => p.Add(b => b.HasPictures, hasPictures).Add(b => b.IsWritingHere, isHere).Add(b => b.OnWrite, () => _asked++));
    }

    [Fact]
    public void WithoutAnEngine_TheButtonSetsItUp()
    {
        TheEngine.Offer = _ => new TaskCompletionSource<EngineOffer>().Task;
        var cut = Block(EngineStates.None);

        Click(cut, "Write captions…");

        cut.FindComponents<SetUpEngineDialog>().Should().ContainSingle();
        _asked.Should().Be(0);
        Click(cut, "Cancel");
        cut.FindComponents<SetUpEngineDialog>().Should().BeEmpty();
    }

    [Fact]
    public void WithAnEngine_TheButtonAsksWhatToWrite()
    {
        var cut = Block(EngineStates.Ready());

        Click(cut, "Write captions…");

        _asked.Should().Be(1);
        cut.FindComponents<SetUpEngineDialog>().Should().BeEmpty();
    }

    [Fact]
    public void WithoutPictures_ThereIsNothingToWrite()
    {
        Block(EngineStates.Ready(), hasPictures: false).Find("button").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void WhileItIsInstalled_TheStepIsNamed()
    {
        var cut = Block(EngineStates.Installing(4));

        cut.Markup.Should().Contain("Step 4 of 7: PyTorch for your graphics card");
        cut.Find(".eng-bar i").GetAttribute("style").Should().Be("width:42.9%");
        cut.Find("a[href='engine']").TextContent.Should().Be("Show the steps");
        cut.FindAll("button").Should().BeEmpty();

        Becomes(EngineStates.Installing(6, done: EngineStates.GB, all: 2 * EngineStates.GB));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Step 6 of 7: Caption model").And.Contain("1.0 GB of 2.0 GB"));
        cut.Find(".eng-bar i").GetAttribute("style").Should().Be("width:78.6%");
    }

    [Fact]
    public void AnInstallationThatStopped_SaysWhy_AndCanGoOn()
    {
        var cut = Block(EngineStates.Stopped(4, "PyTorch could not be downloaded."));

        cut.Markup.Should().Contain("PyTorch could not be downloaded.");
        cut.Find("a[href='engine']").TextContent.Should().Be("Show the steps");
        Click(cut, "Try again");
        TheEngine.Calls.Should().Equal("again");
    }

    [Fact]
    public void ACardThatCannotDoIt_IsSaid_AndTypingStays()
    {
        var cut = Block(EngineStates.CannotRun);

        cut.Markup.Should().Contain("Not possible on this PC").And.Contain("has 6 GB of memory").And.Contain("Typing works as before");
        cut.FindAll("button").Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, "Writing…", null)]
    [InlineData(false, "Write captions…", "Studio is writing captions for another dataset.")]
    public void DuringARun_TheButtonIsOff_AndSaysWhy(bool isHere, string label, string? why)
    {
        Writer.Current = EngineStates.Run(done: 2, count: 14);

        var cut = Block(EngineStates.Ready(), isHere: isHere);

        cut.Find("button").TextContent.Trim().Should().Be(label);
        cut.Find("button").HasAttribute("disabled").Should().BeTrue();
        if (why is not null) cut.Markup.Should().Contain(why);
        cut.Markup.Should().NotContain("Secret");
    }

    // Something lay in the folder, or it could not be made: the dialog has closed long ago.
    [Fact]
    public void AnInstallationThatCouldNotBegin_SaysWhy()
    {
        var cut = Block(EngineStates.None with { Problem = "There is something in this folder now. Choose another one." });

        cut.Find("[role=alert]").TextContent.Should().Be("There is something in this folder now. Choose another one.");
        cut.Find("button").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void AnEngineThatIsBeingRemoved_WritesNothing()
    {
        var cut = Block(EngineStates.Ready() with { IsRemoving = true });

        cut.FindAll("button").Should().BeEmpty();
        cut.Markup.Should().Contain("The engine is being removed");
    }

    [Fact]
    public void AModelThatIsGone_CanBeFetched()
    {
        var cut = Block(EngineStates.Ready(modelIsThere: false));

        cut.Markup.Should().Contain("The caption model is not there any more.");
        Click(cut, "Fetch it");
        TheEngine.Calls.Should().Equal("fetch model");
    }

    [Fact]
    public void AFolderThatIsGone_LeadsToThePage()
    {
        var cut = Block(EngineStates.Gone);

        cut.Markup.Should().Contain("The engine's folder cannot be found.");
        cut.Find("a[href='engine']").TextContent.Should().Be("Show the engine");
        cut.FindAll("button").Should().BeEmpty();
    }

    [Fact]
    public void BeforeStudioHasLooked_TheButtonIsOff()
    {
        Block(EngineStates.NotLooked).Find("button").HasAttribute("disabled").Should().BeTrue();
    }
}
