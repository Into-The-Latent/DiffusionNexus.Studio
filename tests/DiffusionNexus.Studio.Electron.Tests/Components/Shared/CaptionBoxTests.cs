using Bunit;
using DiffusionNexus.Studio.Electron.Components.Shared;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Shared;

/// <summary>A caption with its undo steps, and the box it is typed into.</summary>
public class CaptionBoxTests : BunitContext
{
    private sealed class Captioned(string text) : ICaptionedItem
    {
        public CaptionHistory Caption { get; } = new(text);

        public CaptionNote? CaptionNote { get; set; }
    }

    private int _commits;

    private IRenderedComponent<CaptionBox> RenderBox(ICaptionedItem item) =>
        Render<CaptionBox>(p => p.Add(b => b.Item, item).Add(b => b.Rows, 3).Add(b => b.OnCommitted, () => { _commits++; }));

    private static string Text(IRenderedComponent<CaptionBox> cut) => cut.Find("textarea").GetAttribute("value")!;

    // ---------- the history ----------

    [Fact]
    public void History_GoesBackAndForth()
    {
        var history = new CaptionHistory("one");
        history.Commit("two").Should().BeTrue();
        history.Commit("three").Should().BeTrue();

        history.Undo();
        history.Text.Should().Be("two");
        history.Undo();
        (history.Text, history.CanUndo, history.CanRedo).Should().Be(("one", false, true));
        history.Redo();
        history.Text.Should().Be("two");

        history.Commit("other");
        history.CanRedo.Should().BeFalse("another way was taken");
    }

    [Fact]
    public void History_TheSameText_IsNoStep()
    {
        var history = new CaptionHistory("one");

        history.Commit("one").Should().BeFalse();

        history.CanUndo.Should().BeFalse();
    }

    // Somebody else wrote the file while the user typed: their text is one step back, not lost.
    [Fact]
    public void History_AnotherText_IsOneStepBack()
    {
        var history = new CaptionHistory("one");
        history.Commit("mine");

        history.PutBehind("theirs");

        history.Text.Should().Be("mine");
        history.Undo();
        history.Text.Should().Be("theirs");
        history.Undo();
        history.Text.Should().Be("one");
    }

    // ---------- the box ----------

    [Fact]
    public void Leaving_TheBox_CommitsTheText()
    {
        var item = new Captioned("one");
        var cut = RenderBox(item);
        Text(cut).Should().Be("one");

        cut.Find("textarea").Change("two");

        item.Caption.Text.Should().Be("two");
        _commits.Should().Be(1);
    }

    [Fact]
    public void UndoAndRedo_AreCommitsToo()
    {
        var item = new Captioned("one");
        var cut = RenderBox(item);
        cut.Find(".cap-undo").HasAttribute("disabled").Should().BeTrue();
        cut.Find("textarea").Change("two");

        cut.Find(".cap-undo").Click();
        Text(cut).Should().Be("one");
        cut.Find(".cap-redo").Click();
        Text(cut).Should().Be("two");

        _commits.Should().Be(3, "what the box shows is what is saved");
    }

    [Fact]
    public void SaysWhatBecameOfTheText()
    {
        var item = new Captioned("one") { CaptionNote = new CaptionNote("The caption could not be saved: in use", Failed: true) };
        var cut = RenderBox(item);

        cut.Find(".cap-note.failed").TextContent.Should().Contain("in use");
        cut.Find(".cap-again").Click();
        _commits.Should().Be(1, "the same text is saved again");

        item.CaptionNote = new CaptionNote("Changed by another program. Undo brings its text back.", Failed: false);
        cut.Render();
        cut.FindAll(".cap-again").Should().BeEmpty();
        cut.Find(".cap-note").TextContent.Should().Contain("another program");
    }
}
