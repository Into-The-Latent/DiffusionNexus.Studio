using Bunit;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Layout;

/// <summary>The question on the screen before Studio closes (#191).</summary>
public class ClosingQuestionDialogTests : BunitContext
{
    private readonly ClosingBench _bench = new();

    public ClosingQuestionDialogTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_bench.Sut);
    }

    private static InstallationRow Comfy(ProgramState state = ProgramState.Installing) => ClosingBench.Row("My Comfy", state);

    private static string Says(IRenderedComponent<ClosingQuestionDialog> cut) => cut.Find(".cl-say").TextContent.Trim();

    private static (string Name, string Stands)[] Rows(IRenderedComponent<ClosingQuestionDialog> cut) =>
        [.. cut.FindAll(".cl-item").Select(r => (r.QuerySelector(".cl-name")!.TextContent, r.QuerySelector(".cl-stands")!.TextContent))];

    [Fact]
    public void Nothing_is_there_without_a_question()
    {
        _bench.With(Comfy());

        Render<ClosingQuestionDialog>().Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void It_names_what_is_being_installed_and_says_what_is_lost()
    {
        _bench.With(Comfy(), ClosingBench.Row("My Forge", ProgramState.Waiting));
        var cut = Render<ClosingQuestionDialog>();

        _bench.Sut.Pressed();

        cut.WaitForAssertion(() => cut.Find("h3").TextContent.Should().Be("Close Studio?"));
        Rows(cut).Should().Equal(("My Comfy", "is being installed"), ("My Forge", "waits for its turn"));
        Says(cut).Should().Be("An installation ends when Studio closes. You can try it again the next time, but it begins anew.");
        cut.FindAll(".dlg-foot button").Select(b => b.TextContent.Trim()).Should().Equal("Go on installing", "Close Studio");
        cut.FindAll(".dlg-foot button, .cl-item").Should().OnlyContain(e => !string.IsNullOrEmpty(e.GetAttribute("title")), "each of them says what it is");
        cut.Find(".dlg-go").ClassList.Should().Contain("danger");
    }

    [Theory]
    [InlineData(4, "An installation ends when Studio closes. You can try it again the next time, but it begins anew.")]
    [InlineData(6, "Studio's engine is only getting its model: that goes on by itself the next time Studio starts.")]
    [InlineData(7, "Studio's engine is only being tried out: you can have that done again the next time.")]
    public void Of_the_engine_it_says_what_is_true_of_its_step(int step, string says)
    {
        _bench.With();
        _bench.Engine.Current = EngineStates.Installing(step);
        _bench.Sut.Pressed();

        var cut = Render<ClosingQuestionDialog>();

        Rows(cut).Should().Equal(("Studio's engine", "is being installed"));
        Says(cut).Should().Be(says);
        cut.Find(".cl-item").GetAttribute("title").Should().Be("Studio is at work on it. It stops when Studio closes.", "what comes after that is in the text");
        cut.Find(".dlg-go").GetAttribute("title").Should().Be("Closes Studio. What is being installed stops with it.");

        _bench.Programs(ClosingBench.Row("My Forge", ProgramState.Waiting));
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(2));
        Says(cut).Should().StartWith("An installation ends when Studio closes.").And.EndWith(step == 4 ? "begins anew." : says);
    }

    [Fact]
    public void Each_press_is_answered_once_the_question_is_on_the_screen()
    {
        _bench.With(Comfy());
        var cut = Render<ClosingQuestionDialog>();
        JSInterop.Mode = JSRuntimeMode.Strict;
        JSInterop.SetupVoid("dnShell.openDialog", _ => true).SetVoidResult();
        var page = JSInterop.SetupVoid("dnShell.answers");

        _bench.Sut.Pressed();
        cut.WaitForAssertion(() => page.Invocations.Should().ContainSingle());
        _bench.Door.Told.Should().BeEmpty("the browser has not answered yet");

        page.SetVoidResult();
        cut.WaitForAssertion(() => _bench.Door.Told.Should().Equal("shown"));

        _bench.Sut.Pressed();
        cut.WaitForAssertion(() => _bench.Door.Told.Should().Equal("shown", "shown"));
        _bench.Programs(Comfy(ProgramState.Waiting));
        cut.WaitForAssertion(() => Rows(cut).Should().Equal(("My Comfy", "waits for its turn")));
        page.Invocations.Should().HaveCount(2, "what changes in the question is no new press");
    }

    [Fact]
    public void A_page_that_does_not_answer_says_nothing()
    {
        _bench.With(Comfy());
        var cut = Render<ClosingQuestionDialog>();
        JSInterop.SetupVoid("dnShell.answers").SetException(new Microsoft.JSInterop.JSDisconnectedException("gone"));

        _bench.Sut.Pressed();

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().ContainSingle());
        _bench.Door.Told.Should().BeEmpty();
    }

    [Fact]
    public void Going_on_closes_the_question_and_nothing_else()
    {
        _bench.With(Comfy());
        _bench.Sut.Pressed();
        var cut = Render<ClosingQuestionDialog>();
        _bench.Door.Told.Clear();

        cut.Find(".dlg-cancel").Click();

        cut.FindAll(".dlg").Should().BeEmpty();
        _bench.Door.Told.Should().Equal("stay");

        _bench.Sut.Pressed();
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().ContainSingle());
        cut.Find(".dlg").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _bench.Door.Told.Count(t => t == "stay").Should().Be(2);
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public void The_red_button_closes_Studio()
    {
        _bench.With(Comfy());
        _bench.Sut.Pressed();
        var cut = Render<ClosingQuestionDialog>();
        _bench.Later();

        cut.Find(".dlg-go").Click();

        _bench.Door.Told.Should().EndWith("close");
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public void When_all_is_over_it_says_so_in_its_place()
    {
        _bench.With(Comfy());
        _bench.Sut.Pressed();
        var cut = Render<ClosingQuestionDialog>();

        _bench.Programs();

        cut.WaitForAssertion(() => Rows(cut).Should().Equal(("My Comfy", "is over")));
        Says(cut).Should().Be("It has ended in the meantime, so nothing is lost any more.");
        cut.Find(".cl-item").GetAttribute("title").Should().Be("Its installation has ended in the meantime. Its card says what came of it.");
        cut.FindAll(".dlg-foot button").Select(b => b.TextContent.Trim()).Should().Equal("Stay in Studio", "Close Studio");
        cut.Find(".dlg-go").ClassList.Should().NotContain("danger");
    }

    // It has no card.
    [Fact]
    public void Of_the_engine_it_says_where_to_look()
    {
        _bench.With();
        _bench.Engine.Current = EngineStates.Installing(4);
        _bench.Sut.Pressed();
        var cut = Render<ClosingQuestionDialog>();

        _bench.Engine.Current = EngineStates.Ready();

        cut.WaitForAssertion(() => cut.Find(".cl-item").GetAttribute("title").Should().Be("Its installation has ended in the meantime. Its own page, “Engine”, says what came of it."));
    }

    [Fact]
    public void Before_an_update_it_speaks_of_the_restart()
    {
        _bench.With(Comfy());
        var restarts = 0;
        _bench.Sut.Restart(() => restarts++);
        var cut = Render<ClosingQuestionDialog>();

        cut.Find("h3").TextContent.Should().Be("Restart Studio?");
        Says(cut).Should().Be("An installation ends when Studio restarts. You can try it again afterwards, but it begins anew.");
        _bench.Later();
        cut.Find(".dlg-go").TextContent.Trim().Should().Be("Restart Studio");
        cut.Find(".dlg-go").Click();

        restarts.Should().Be(1);
        cut.FindAll(".dlg").Should().BeEmpty();
        _bench.Door.Told.Should().BeEmpty();
    }
}
