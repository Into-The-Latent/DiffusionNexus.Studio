using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Services.Closing;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Closing;

/// <summary>Studio asks before it closes, and before it restarts for an update, while something is being installed (#191).</summary>
public class StudioClosingTests
{
    private readonly ClosingBench _bench = new();

    private StudioClosing Sut => _bench.Sut;

    private List<string> Told => _bench.Door.Told;

    private static InstallationRow Comfy(ProgramState state = ProgramState.Installing) => ClosingBench.Row("My Comfy", state);

    private static InstallationRow Forge(ProgramState state = ProgramState.Waiting) => ClosingBench.Row("My Forge", state);

    // ---------- what is held ----------

    [Fact]
    public void Nothing_is_being_installed_and_the_window_is_told_nothing()
    {
        Sut.Watch(_bench.Door);
        _bench.Programs(ClosingBench.Row("Old one", ProgramState.Running, isInstalled: true));
        _bench.Engine.Current = EngineStates.Ready();

        Told.Should().BeEmpty("a closing without an installation waits for nobody");
        Sut.Pressed();
        Told.Should().BeEmpty();
        Sut.Question.Should().BeNull();
    }

    [Theory]
    [InlineData(ProgramState.Installing, true)]
    [InlineData(ProgramState.Waiting, true)]
    [InlineData(ProgramState.Stopping, false)]
    [InlineData(ProgramState.Checking, false)]
    [InlineData(ProgramState.Removing, false)]
    [InlineData(ProgramState.NotInstalled, false)]
    public void A_program_counts_while_it_is_installed_or_waits_for_it(ProgramState state, bool counts)
    {
        Sut.Watch(_bench.Door);

        _bench.Programs(Comfy(state));

        Told.Should().Equal(counts ? ["hold 1"] : []);
    }

    [Fact]
    public void What_another_Studio_installs_is_that_ones_business()
    {
        Sut.Watch(_bench.Door);

        _bench.Programs(ClosingBench.Row("Theirs", ProgramState.Installing, said: "Another Studio on this PC is at work on it."));

        Told.Should().BeEmpty();
    }

    [Fact]
    public void An_update_of_a_program_goes_on_by_itself_and_is_not_asked_for()
    {
        Sut.Watch(_bench.Door);

        _bench.Programs(ClosingBench.Row("Trainer", ProgramState.Updating, isInstalled: true));

        Told.Should().BeEmpty();
    }

    [Fact]
    public void The_engine_counts_too_until_the_user_stops_it()
    {
        Sut.Watch(_bench.Door);

        _bench.Engine.Current = EngineStates.Installing(3);
        _bench.Engine.Current = EngineStates.Installing(4);
        _bench.Engine.Current = EngineStates.Installing(4, isStopping: true);

        Told.Should().Equal("hold 1", "let go 2");
    }

    [Fact]
    public void What_began_before_the_window_was_there_counts()
    {
        _bench.Programs(Comfy());

        Sut.Watch(_bench.Door);

        Told.Should().Equal("hold 1");
    }

    [Fact]
    public void The_window_is_told_again_when_the_bridge_was_gone()
    {
        Sut.Watch(_bench.Door);
        _bench.Door.Failure = new InvalidOperationException("no bridge");
        _bench.Programs(Comfy());
        _bench.Programs(Comfy(), Forge());
        _bench.Door.Failure = null;

        _bench.Programs(Forge());

        Told.Should().Equal("hold 3");
        _bench.Log.Log.Lines.Should().ContainSingle(l => l.Level == LineLevel.Warning, "said once, not at every step");
    }

    // ---------- the question ----------

    [Fact]
    public void A_press_asks_and_names_what_is_being_installed()
    {
        _bench.With(Comfy(), Forge());
        _bench.Engine.Current = EngineStates.Installing(2);

        Sut.Pressed();

        var question = Sut.Question!;
        question.IsRestart.Should().BeFalse();
        question.Items.Select(i => (i.Name, i.Standing)).Should().Equal(
            ("My Comfy", ClosingStanding.Installing), ("My Forge", ClosingStanding.Waiting), ("Studio's engine", ClosingStanding.Installing));
        Told.Should().BeEmpty("only the page knows whether the question is on the screen");

        Sut.Shown(question.Press);
        Told.Should().Equal("shown");
    }

    [Fact]
    public void Every_press_needs_an_answer_of_the_page_of_its_own()
    {
        _bench.With(Comfy());
        Sut.Pressed();
        var first = Sut.Question!.Press;

        Sut.Pressed();

        Sut.Question!.Press.Should().NotBe(first);
        Sut.Shown(first);
        Told.Should().BeEmpty("that was the press before");
        Sut.Shown(Sut.Question.Press);
        Told.Should().Equal("shown");
    }

    [Fact]
    public void Go_on_installing_keeps_everything_as_it_is()
    {
        _bench.With(Comfy());
        Sut.Pressed();

        Sut.GoOn();

        Sut.Question.Should().BeNull();
        Told.Should().Equal("stay");

        Sut.Pressed();
        Sut.Question.Should().NotBeNull("the next press asks again");
    }

    [Fact]
    public void Closing_all_the_same_closes_and_asks_no_more()
    {
        _bench.With(Comfy());
        Sut.Pressed();
        _bench.Later();

        Sut.CloseAllTheSame();

        Sut.Question.Should().BeNull();
        Told.Should().Equal("close");

        // The window tells of this closing too.
        Sut.Pressed();
        Sut.Question.Should().BeNull();
        Told.Should().Equal("close");
    }

    [Fact]
    public void The_second_click_of_a_double_click_closes_nothing()
    {
        _bench.With(Comfy());
        Sut.Pressed();
        _bench.Later(399);

        Sut.CloseAllTheSame();

        Told.Should().BeEmpty();
        Sut.Question.Should().NotBeNull();
        _bench.Later(1);
        Sut.CloseAllTheSame();
        Told.Should().Equal("close");
    }

    [Fact]
    public void It_ended_between_the_press_and_the_question_and_Studio_closes()
    {
        _bench.With(Comfy());
        _bench.Programs();
        Told.Clear();

        Sut.Pressed();

        Sut.Question.Should().BeNull();
        Told.Should().Equal("nothing to ask");
    }

    [Fact]
    public void The_question_follows_what_happens_and_keeps_its_rows()
    {
        _bench.With(Comfy(), Forge());
        Sut.Pressed();
        var changes = 0;
        Sut.Changed += () => changes++;

        _bench.Programs(Comfy() with { Installing = new InstallProgress(9, "Installing PyTorch", 3, 8, null) }, Forge());
        changes.Should().Be(0, "its steps are no news for the question");

        _bench.Programs(Forge(ProgramState.Installing));
        Sut.Question!.Items.Select(i => i.Standing).Should().Equal(ClosingStanding.Over, ClosingStanding.Installing);
        changes.Should().Be(1);

        _bench.Programs();
        Sut.Question!.Items.Select(i => i.Standing).Should().Equal(ClosingStanding.Over, ClosingStanding.Over);
        Sut.Question.IsOver.Should().BeTrue();

        _bench.Later();
        Sut.CloseAllTheSame();
        Told.Should().Equal("let go 2", "close");
    }

    // ---------- an update ----------

    [Fact]
    public void An_update_restarts_at_once_when_nothing_is_being_installed()
    {
        var restarts = 0;
        _bench.With();

        Sut.Restart(() => restarts++);

        restarts.Should().Be(1);
        Sut.Question.Should().BeNull();
    }

    [Fact]
    public void An_update_asks_first_while_something_is_being_installed()
    {
        var restarts = 0;
        _bench.With(Comfy());

        Sut.Restart(() => restarts++);
        Sut.Question!.IsRestart.Should().BeTrue();
        Sut.GoOn();
        restarts.Should().Be(0);
        Sut.Question.Should().BeNull();

        Sut.Restart(() => restarts++);
        _bench.Later();
        Sut.CloseAllTheSame();
        restarts.Should().Be(1);
        Sut.Question.Should().BeNull("when the setup program cannot be started, Studio goes on");
        Told.Should().BeEmpty("no closing waits for an answer");

        Sut.Pressed();
        Sut.Question.Should().NotBeNull("the update did not come, and Studio is still there");
    }

    [Fact]
    public void A_press_while_the_update_is_asked_for_is_about_closing()
    {
        var restarts = 0;
        _bench.With(Comfy());
        Sut.Restart(() => restarts++);

        Sut.Pressed();

        Sut.Question!.IsRestart.Should().BeFalse();
        _bench.Later();
        Sut.CloseAllTheSame();
        restarts.Should().Be(0);
        Told.Should().Equal("close");
    }

    // The press runs beside the page, so a click on "Restart and install" may be handled after it. The window waits for the answer to the press and would close without one.
    [Fact]
    public void An_update_that_is_asked_for_after_a_press_leaves_that_question_open()
    {
        var restarts = 0;
        _bench.With(Comfy());
        Sut.Pressed();
        var asked = Sut.Question;

        Sut.Restart(() => restarts++);

        Sut.Question.Should().BeSameAs(asked);
        Sut.GoOn();
        Told.Should().Equal("stay");

        Sut.Pressed();
        _bench.Programs();
        Told.Clear();
        Sut.Restart(() => restarts++);
        Sut.Question!.IsOver.Should().BeTrue("also when nothing of it is left");
        restarts.Should().Be(0);
    }

    [Fact]
    public void A_restart_that_throws_is_an_error_in_the_log_and_not_on_the_page()
    {
        _bench.With();

        Sut.Restart(() => throw new InvalidOperationException("no bridge"));

        _bench.Log.Line("Studio could not restart for its update.").Level.Should().Be(LineLevel.Error);
    }

    // ---------- the log ----------

    // The installations end with Studio, and the bridge to Electron is gone by then. That nobody can be told is no news.
    [Fact]
    public void Once_Studio_closes_the_window_is_told_nothing_more()
    {
        _bench.With(Comfy());
        Sut.Pressed();
        _bench.Later();
        Sut.CloseAllTheSame();
        _bench.Door.Failure = new InvalidOperationException("no bridge");

        _bench.Programs();

        _bench.Log.Log.Lines.Should().NotContain(l => l.Level == LineLevel.Warning);
    }

    // The window tells of its closing also when the update ends Studio: nobody is asked then, and the log must not say so.
    [Fact]
    public void After_a_restart_was_agreed_to_the_log_still_says_what_is_true()
    {
        _bench.With(Comfy());
        Sut.Restart(() => { });
        _bench.Later();
        Sut.CloseAllTheSame();
        Sut.Pressed();

        _bench.Log.Messages.Should().Equal(
            "Studio is to restart for an update, and 1 installation is not finished.", "Studio restarts, and the installation ends with it.",
            "Studio's window is to be closed, and 1 installation is not finished.");
    }

    [Fact]
    public void The_log_says_what_was_asked_and_answered_without_names()
    {
        _bench.With(Comfy(), Forge());
        Sut.Pressed();
        Sut.GoOn();
        Sut.Pressed();
        _bench.Later();
        Sut.CloseAllTheSame();

        _bench.Log.Messages.Should().Equal(
            "Studio's window is to be closed, and 2 installations are not finished.", "Studio stays open, and the installations go on.",
            "Studio's window is to be closed, and 2 installations are not finished.", "Studio closes, and the installations end with it.");
        _bench.Log.NoMessageHolds("My Comfy", "My Forge");
        _bench.Log.Log.Lines[0].Detail.Should().Contain("My Comfy").And.Contain("My Forge");
    }
}
