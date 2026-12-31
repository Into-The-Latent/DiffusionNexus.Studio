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

        public CaptionMark? CaptionMark { get; set; }

        /// <summary>How many boxes have the cursor in this caption.</summary>
        public int Cursors { get; private set; }

        public IDisposable StartTyping()
        {
            Cursors++;
            return new Cursor(() => Cursors--);
        }

        private sealed class Cursor(Action end) : IDisposable
        {
            public void Dispose() => end();
        }
    }

    private int _commits;

    private IRenderedComponent<CaptionBox> RenderBox(ICaptionedItem item) =>
        Render<CaptionBox>(p => p.Add(b => b.Item, item).Add(b => b.Rows, 3).Add(b => b.OnCommitted, () => { _commits++; }));

    private static string Text(IRenderedComponent<CaptionBox> cut) => cut.Find("textarea").GetAttribute("value")!;

    // ---------- the engine writes captions too (#117) ----------

    [Theory]
    [InlineData("", "Write")]
    [InlineData("a robot", "Recaption")]
    public void Write_IsThere_OnlyWhereSomebodyCanWrite(string text, string label)
    {
        RenderBox(new Captioned(text)).FindAll(".cap-write").Should().BeEmpty();

        var writes = 0;
        var cut = Render<CaptionBox>(p => p.Add(b => b.Item, new Captioned(text)).Add(b => b.OnCommitted, () => { }).Add(b => b.OnWrite, () => { writes++; }));
        cut.Find(".cap-write").TextContent.Trim().Should().Be(label);
        cut.Find(".cap-write").GetAttribute("title")!.Contains("Undo brings it back").Should().Be(text.Length > 0, "an empty box has nothing to lose");
        cut.Find(".cap-write").Click();
        writes.Should().Be(1);
    }

    [Fact]
    public void WhileItIsWritten_NobodyTypesInIt()
    {
        var item = new Captioned("one") { CaptionMark = new CaptionMark(CaptionMarkKind.Writing, "Writing…") };
        item.Caption.Commit("two");

        var cut = RenderBox(item);

        cut.Find("textarea").HasAttribute("readonly").Should().BeTrue();
        cut.Find(".cap-undo").HasAttribute("disabled").Should().BeTrue("it would change the text the engine is replacing");
        cut.Find(".cap-note").TextContent.Trim().Should().Be("Writing…");
    }

    [Theory]
    [InlineData(CaptionMarkKind.Waiting, "Waits its turn", "cap-note")]
    [InlineData(CaptionMarkKind.New, "New · saved", "cap-note new")]
    [InlineData(CaptionMarkKind.Skipped, "You typed here: it stays as it is.", "cap-note")]
    [InlineData(CaptionMarkKind.Failed, "The engine gave no text for this picture.", "cap-note failed")]
    public void WhatBecameOfIt_IsSaid_AndTheBoxStaysTheUsers(CaptionMarkKind kind, string text, string css)
    {
        var cut = RenderBox(new Captioned("one") { CaptionMark = new CaptionMark(kind, text) });

        cut.Find(".cap-note").TextContent.Trim().Should().Be(text);
        cut.Find(".cap-note").ClassName.Should().Be(css);
        cut.Find("textarea").HasAttribute("readonly").Should().BeFalse();
        cut.FindAll(".cap-write").Should().BeEmpty("nobody can write here");
    }

    [Fact]
    public void AFailedOne_CanBeWrittenAgain()
    {
        var writes = 0;
        var item = new Captioned("") { CaptionMark = new CaptionMark(CaptionMarkKind.Failed, "The engine gave no text for this picture.") };
        var cut = Render<CaptionBox>(p => p.Add(b => b.Item, item).Add(b => b.OnCommitted, () => { _commits++; }).Add(b => b.OnWrite, () => { writes++; }));

        cut.FindAll(".cap-write").Should().ContainSingle("one button for one job").Which.TextContent.Trim().Should().Be("Try again");
        cut.Find(".cap-write").Click();

        (writes, _commits).Should().Be((1, 0));
    }

    // A text of the user's that is not on the disk matters more than what the engine did.
    [Fact]
    public void ATextThatCouldNotBeSaved_IsSaidFirst()
    {
        var cut = RenderBox(new Captioned("one")
        {
            CaptionNote = new CaptionNote("Not saved: the file is in use.", Failed: true), CaptionMark = new CaptionMark(CaptionMarkKind.New, "New · saved"),
        });

        cut.Find(".cap-note").TextContent.Should().Contain("Not saved");
    }

    [Fact]
    public void TheCursorInTheBox_IsTold_UntilTheTextIsSaved()
    {
        var item = new Captioned("one");
        var saving = new TaskCompletionSource();
        var cut = Render<CaptionBox>(p => p.Add(b => b.Item, item).Add(b => b.OnCommitted, () => saving.Task));

        cut.Find("textarea").Focus();
        item.Cursors.Should().Be(1);
        cut.Find("textarea").Focus();
        item.Cursors.Should().Be(1, "it is one box");

        _ = cut.Find("textarea").ChangeAsync(new() { Value = "two" });
        _ = cut.Find("textarea").BlurAsync(new());
        item.Cursors.Should().Be(1, "its text is on its way to the disk");

        cut.InvokeAsync(saving.SetResult);
        cut.WaitForAssertion(() => item.Cursors.Should().Be(0));
    }

    [Fact]
    public async Task ABoxThatGoes_TakesItsCursorAlong()
    {
        var item = new Captioned("one");
        var cut = RenderBox(item);
        cut.Find("textarea").Focus();

        await DisposeComponentsAsync();

        item.Cursors.Should().Be(0);
    }

    // The viewer shows the next picture in the same box.
    [Fact]
    public void AnotherPictureInTheBox_TakesTheCursorOver()
    {
        var (first, second) = (new Captioned("one"), new Captioned("two"));
        var cut = RenderBox(first);
        cut.Find("textarea").Focus();

        cut.Render(p => p.Add(b => b.Item, second));

        (first.Cursors, second.Cursors).Should().Be((0, 1));
        cut.Find("textarea").Blur();
        cut.WaitForAssertion(() => second.Cursors.Should().Be(0));
    }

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
