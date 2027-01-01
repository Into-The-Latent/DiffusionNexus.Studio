using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Components.Console;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Console;

/// <summary>What the user's programs write, in the console (#170).</summary>
public sealed class ConsoleProgramTests : InstallationsContext
{
    private IRenderedComponent<ConsoleDrawer> Drawer(string? program = null)
    {
        Sut.LookAsync().GetAwaiter().GetResult();
        if (program is not null) Panel.OpenProgram(program);
        return Render<ConsoleDrawer>();
    }

    private void Write(string id, string text) => File.AppendAllText(Sut.OutputFileOf(id)!, text);

    // The console draws itself a few times a second at most.
    private void Drawn(Action assertion, IRenderedComponent<ConsoleDrawer> cut)
    {
        Clock.Advance(RedrawLimit.Interval);
        cut.WaitForAssertion(assertion, PatientWaits.Guard);
    }

    private static string Text(IRenderedComponent<ConsoleDrawer> cut) => cut.Find(".con-output").TextContent;

    private static string State(IRenderedComponent<ConsoleDrawer> cut) => cut.Find(".con-state").TextContent.Trim();

    private async Task Ticks(Func<bool> until, string what) => await Wait.Until(() =>
    {
        Clock.Advance(ProgramView.Every);
        return until();
    }, what);

    [Fact]
    public async Task EachInstallation_HasATile_AndStudiosOwnLogIsTheFirst()
    {
        await AddToolkit();
        await AddComfy();
        StudioLines.Add(Clock.GetUtcNow(), LineLevel.Info, "x", "a line of Studio's", null);

        var cut = Drawer();

        cut.FindAll(".con-pick").Select(b => b.TextContent.Trim()).Should().Equal("Studio", "Trainer", "Comfy");
        cut.Find(".con-pick[aria-pressed=true]").TextContent.Trim().Should().Be("Studio");
        cut.Markup.Should().Contain("a line of Studio's");
        cut.FindAll(".con-levels").Should().ContainSingle();
    }

    [Fact]
    public void WithoutInstallations_ItIsAsItWas() => Drawer().FindAll(".con-tiles").Should().BeEmpty();

    [Fact]
    public async Task AClickOnATile_ShowsWhatItWrites_ASecondOneStudiosLog()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        StudioLines.Add(Clock.GetUtcNow(), LineLevel.Info, "x", "a line of Studio's", null);
        var cut = Drawer();

        await Click(cut, "Comfy");
        cut.WaitForAssertion(() => Text(cut).Should().Be("one"), PatientWaits.Guard);
        cut.Markup.Should().NotContain("a line of Studio's");
        cut.FindAll(".con-levels, .con-export").Should().BeEmpty("they are of Studio's log");

        await Click(cut, "Comfy");
        cut.Markup.Should().Contain("a line of Studio's");
        cut.FindAll(".con-output").Should().BeEmpty();
    }

    [Fact]
    public async Task ItGoesOn_WhileTheProgramRuns_AndKeepsTheLastLinesAfterItsEnd()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Be("one"), PatientWaits.Guard);
        State(cut).Should().Be("Starting");

        Write(id, "two\n");
        await Ticks(() => Text(cut).Contains("two"), "the new line");

        Write(id, "Traceback: no such file\n");
        Programs.Running.Clear();
        await Ticks(() => State(cut) == "Failed", "its end");
        cut.WaitForAssertion(() => Text(cut).Should().EndWith("no such file"), PatientWaits.Guard);
        cut.Find(".con-more-state").TextContent.Should().Contain("It ended before its page was there.");
    }

    [Fact]
    public async Task ItSaysHowLongItStarts_AndThatNothingIsNew_AndWhenItsPageIsThere()
    {
        var id = await AddToolkit();
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => cut.Find(".con-empty").TextContent.Should().Be("It has not written anything yet."), PatientWaits.Guard);

        for (var i = 0; i < 70; i++) await Later(1);
        Drawn(() => cut.Find(".con-more-state").TextContent.Should().Be("for 1 min 10 s · nothing new for 1 min 10 s"), cut);

        Pages.Answering.Add(ToolkitPage);
        await Later(1);
        Drawn(() => (State(cut), cut.Find(".con-more-state").TextContent).Should().Be(("Running", ToolkitPage)), cut);
    }

    // It may name anything: a prompt, a file, a training.
    [Fact]
    public async Task InSfwMode_ItIsClosed_AndSaysThatItWrites_UntilAsked_AndAgainAfterASwitch()
    {
        var id = await AddComfy();
        Programs.Writes = "a very naughty prompt";
        await Sut.StartAsync(id);
        Mode.Mode = ContentMode.Sfw;
        var cut = Drawer(id);
        cut.WaitForAssertion(() => cut.Find(".con-closed").TextContent.Should().Contain("Closed in SFW mode").And.Contain("It has written 21 B so far, the last of it 0 s ago."), PatientWaits.Guard);
        cut.Markup.Should().NotContain("naughty");
        cut.FindAll(".con-copy, .con-file").Should().BeEmpty();

        await Click(cut, "Show it");
        cut.WaitForAssertion(() => Text(cut).Should().Contain("naughty"), PatientWaits.Guard);
        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Nsfw));
        cut.Markup.Should().Contain("naughty");
        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Sfw));
        cut.Markup.Should().NotContain("naughty");
    }

    [Fact]
    public async Task AProgramsOutput_CanBeCopied_AndOpenedWhole()
    {
        var id = await AddComfy();
        Programs.Writes = "one\ntwo\n";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Contain("two"), PatientWaits.Guard);
        await Click(cut, "Open the whole file");
        Desktop.OpenedTexts.Should().Equal(Sut.OutputFileOf(id));
        await Click(cut, "Copy");
        Clipboard.Copied.Single().Should().EndWith("two");
    }

    [Fact]
    public async Task ATile_StartsOpensAndStopsItsProgram()
    {
        var id = await AddToolkit();
        var cut = Drawer();
        string[] Signs() => [.. cut.FindAll($".con-tile[data-id='{id}'] .con-sign").Select(b => b.GetAttribute("aria-label")!)];
        Task Sign(string label)
        {
            Clock.Advance(TimeSpan.FromMilliseconds(500));
            return cut.InvokeAsync(() => cut.Find($"[aria-label='{label}']").ClickAsync(new()));
        }

        Signs().Should().Equal("Launch Trainer");
        await Sign("Launch Trainer");
        Drawn(() => Signs().Should().Equal("Stop Trainer", "Restart Trainer"), cut);
        Panel.Program.Should().Be(id, "the user wants to see what comes of it");

        Pages.Answering.Add(ToolkitPage);
        await Later(1);
        Drawn(() => Signs().Should().Equal("Stop Trainer", "Restart Trainer", "Open Web UI of Trainer"), cut);
        await Sign("Open Web UI of Trainer");
        Desktop.OpenedLocalPages.Should().Equal(ToolkitPage);

        Toolkit.Jobs.Add(FakeAiToolkit.Job("r", "x", DiffusionNexus.Studio.Core.Training.ToolkitStatus.Running));
        await Sign("Stop Trainer");
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("A training is running in it"), PatientWaits.Guard);
        await Click(cut, "Stop it", ".dlg");
        await Sut.Settled;
        Drawn(() => Signs().Should().Equal("Launch Trainer"), cut);
    }

    [Fact]
    public async Task OneThatIsTakenOffTheList_GivesWayToStudiosLog()
    {
        var id = await AddComfy();
        await AddToolkit();
        var cut = Drawer(id);
        cut.FindAll(".con-levels").Should().BeEmpty();
        await Sut.RemoveAsync(id);
        Drawn(() => cut.FindAll(".con-levels").Should().ContainSingle(), cut);
    }

    [Fact]
    public async Task AnExport_HoldsNothingOfAProgram()
    {
        var id = await AddComfy();
        Programs.Writes = "a very naughty prompt";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Contain("naughty"), PatientWaits.Guard);
        StudioLines.Lines.Should().NotContain(l => (l.Message + l.Detail).Contains("naughty"));
    }

    [Fact]
    public void AClickOnTheWarnings_LeadsToStudiosLog()
    {
        Panel.OpenProgram("x");
        Panel.OpenFrom(LineLevel.Warning);
        (Panel.IsOpen, Panel.Program).Should().Be((true, null));
    }
}
