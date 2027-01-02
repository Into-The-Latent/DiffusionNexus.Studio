using Bunit;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>AI-Toolkit started from the training window (#166).</summary>
public sealed class ToolkitStarterTests : DatasetPagesContext
{
    private const string ToolkitPage = "http://127.0.0.1:8675";

    private readonly ManualClock _clock = new(DateTimeOffset.UtcNow);

    protected override TimeProvider Clock => _clock;

    public ToolkitStarterTests()
    {
        Fixture.Picture(@"Robot\V1\a.png");

        // It answers when its page does, as the real one.
        Toolkit.Before = _ =>
        {
            Asked++;
            if (!LocalPages.Answering.Contains(ToolkitPage)) throw new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit is not running.");
        };
    }

    private int Asked { get; set; }

    private string ToolkitFolder(string name = "Trainer")
    {
        var folder = Path.Combine(Fixture.Other, name);
        foreach (var file in new[] { "run.py", @"ui\package.json", @"toolkit\x" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), "");
        }

        return folder;
    }

    private Task<string> Add() => Installations.AddAsync(new Installation("", "Trainer", ToolkitFolder(), InstallationKind.AiToolkit, null));

    private IRenderedComponent<IComponent> OpenDialog()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=train");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".train").Should().NotBeEmpty(), PatientWaits.Guard);
        Press(cut, "Train with AI-Toolkit…");
        cut.WaitForAssertion(() => cut.FindAll(".ts, .tr-name").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
    }

    // What a program does is told from other threads: a button may come a moment later.
    private void Press(IRenderedComponent<IComponent> cut, string text)
    {
        cut.WaitForAssertion(() => cut.FindAll("button").Should().ContainSingle(b => b.TextContent.Trim() == text), PatientWaits.Guard);
        _clock.Advance(TimeSpan.FromMilliseconds(500)); // one at once is taken for a double-click
        Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click());
    }

    private static void Says(IRenderedComponent<IComponent> cut, string text) =>
        cut.WaitForAssertion(() => string.Join(' ', cut.Find(".ts").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Should().Contain(text), PatientWaits.Guard);

    private async Task Later()
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        await Installations.Settled;
    }

    [Fact]
    public async Task ItIsStarted_AndTheWindowGoesOnByItself()
    {
        await Add();
        var cut = OpenDialog();
        Says(cut, "AI-Toolkit is not running.");
        Says(cut, $"Studio can start it for you. It is the one in {ToolkitFolder()}.");

        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
        Says(cut, "This window goes on by itself when it is ready.");
        cut.FindAll(".dlg .dlg-error").Should().BeEmpty();
        Press(cut, "Show what it writes");
        Shell.OpenedTexts.Should().ContainSingle();

        LocalPages.Answering.Add(ToolkitPage);
        await Later();
        cut.WaitForAssertion(() => cut.FindAll(".tr-name").Should().NotBeEmpty(), PatientWaits.Guard);
        cut.FindAll(".ts").Should().BeEmpty();
        Programs.Starts.Should().ContainSingle();
    }

    [Fact]
    public async Task WhyItDidNotStart_IsSaidThere_AndItCanBeTriedAgain()
    {
        await Add();
        Programs.StartError = new InstallationException("Windows did not start it: no.");
        var cut = OpenDialog();
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Windows did not start it: no.");
        Programs.StartError = null;
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");

        cut.WaitForAssertion(() => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Show what it writes"), PatientWaits.Guard);
        Programs.Running.Clear();
        await Wait.Until(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return cut.Find(".ts").TextContent.Contains("It ended before its page was there.");
        }, "its end");
        Press(cut, "Show what it wrote");
        Shell.OpenedTexts.Should().ContainSingle();
    }

    [Fact]
    public async Task AStart_OpensTheConsole_AndSaysHowItGoes()
    {
        var id = await Add();
        var cut = OpenDialog();
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
        var panel = Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Console.ConsolePanelState>();
        (panel.IsOpen, panel.Program).Should().Be((true, id));

        await Wait.Until(() => Installations.OutputFileOf(id) is not null, "its start");
        File.AppendAllText(Installations.OutputFileOf(id)!, "Compiled 12 pages\n");
        await Wait.Until(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return cut.Find(".ts").TextContent.Contains("Compiled 12 pages");
        }, "its last line");
        cut.Find(".ts-big").TextContent.Should().MatchRegex(@"Starting AI-Toolkit… \d+ s");

        await cut.InvokeAsync(() => Mode.SetModeAsync(DiffusionNexus.Studio.Core.Content.ContentMode.Sfw));
        cut.Markup.Should().NotContain("Compiled", "nor in a tooltip");
    }

    [Fact]
    public void WithoutOneInTheList_ItsFolderIsAsked_AndThatOneIsStarted()
    {
        var cut = OpenDialog();
        Says(cut, "Studio can start it for you when it knows where it is.");
        Shell.PickedFolder = Fixture.Other;
        Press(cut, "Choose its folder…");
        Says(cut, "There is no AI-Toolkit in this folder.");

        Shell.PickedFolder = ToolkitFolder();
        Press(cut, "Choose its folder…");
        Says(cut, "Starting AI-Toolkit…");
        cut.WaitForAssertion(() => Programs.Starts.Should().ContainSingle(), PatientWaits.Guard);
        Settings.Settings.Installations.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Name = "AI-Toolkit", Kind = "AiToolkit", IsForTraining = true });
    }

    [Fact]
    public async Task OneThatIsBeingInstalled_IsNamed_AndNotTakenForOneThatRuns()
    {
        await Installations.InstallAsync(new(Guid.NewGuid(), InstallationKind.AiToolkit, "Coming", Path.Combine(Fixture.Other, "coming")));
        var cut = OpenDialog();
        Says(cut, "One is being installed. It can be started here when it is ready.");
        await Installations.EndInstallingAsync();
    }

    // Datasets were exported to it before: Studio knows the folder.
    [Fact]
    public void TheOneOfTheExport_IsProposed()
    {
        Settings.Settings = Settings.Settings with { AiToolkitFolder = ToolkitFolder() };
        var cut = OpenDialog();
        Says(cut, ToolkitFolder());
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
        cut.WaitForAssertion(() => Programs.Starts.Should().ContainSingle(), PatientWaits.Guard);
        Settings.Settings.Installations.Should().ContainSingle();
    }

    // It was closed while the boxes were filled in.
    [Fact]
    public async Task WhatStandsInTheBoxes_Stays()
    {
        await Add();
        LocalPages.Answering.Add(ToolkitPage);
        var cut = OpenDialog();
        cut.WaitForAssertion(() => cut.FindAll(".tr-name").Should().NotBeEmpty(), PatientWaits.Guard);
        Do(cut, () => cut.Find(".tr-name").Input("my_name"));
        LocalPages.Answering.Clear();
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.FindAll(".ts").Should().NotBeEmpty(), PatientWaits.Guard);

        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
        LocalPages.Answering.Add(ToolkitPage);


        // The next look may be asked for only after the clock has moved.
        for (var i = 0; i < 600 && cut.FindAll(".ts").Count > 0; i++)
        {
            await Later();
            await Task.Delay(100);
        }

        cut.FindAll(".ts").Should().BeEmpty();
        cut.Find(".tr-name").GetAttribute("value").Should().Be("my_name");
        cut.FindAll(".dlg .dlg-error").Select(e => e.TextContent.Trim()).Should().OnlyContain(t => t.Length == 0);
    }

    // Its page is there a moment before it can say anything.
    [Fact]
    public async Task WhenTheFirstAnswerFails_ItIsAskedAgain()
    {
        await Add();
        var refused = 0;
        Toolkit.Before = _ =>
        {
            if (!LocalPages.Answering.Contains(ToolkitPage) || refused++ < 2) throw new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit is not running.");
        };
        var cut = OpenDialog();
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
        LocalPages.Answering.Add(ToolkitPage);
        await GoesOn(cut);
    }

    // It is there and has not found itself yet.
    [Fact]
    public async Task ARefusalRightAfterTheStart_DoesNotEndTheWaiting()
    {
        await Add();
        var refused = 0;
        Toolkit.Before = _ =>
        {
            if (!LocalPages.Answering.Contains(ToolkitPage)) throw new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit is not running.");
            if (refused++ < 2) throw new ToolkitException(ToolkitProblem.Refused, "AI-Toolkit refused: it answered with the error 500.");
        };
        var cut = OpenDialog();
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
        LocalPages.Answering.Add(ToolkitPage);
        await GoesOn(cut);
    }

    [Theory]
    [InlineData(ToolkitProblem.Refused, "AI-Toolkit refused: it answered with the error 500.")]
    [InlineData(ToolkitProblem.Locked, "AI-Toolkit asks for a password, and Studio cannot give it one yet.")]
    public async Task OneThatGoesOnRefusing_SaysWhy(ToolkitProblem problem, string sentence)
    {
        await Add();
        Toolkit.Before = _ => throw (LocalPages.Answering.Contains(ToolkitPage)
            ? new ToolkitException(problem, sentence) : new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit is not running."));
        var cut = OpenDialog();
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
        LocalPages.Answering.Add(ToolkitPage);
        await Wait.Until(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return cut.Find(".ts").TextContent.Contains(sentence);
        }, "the reason");
    }

    // Closed where it was started, while it was too busy to answer.
    [Fact]
    public async Task WhenTheUserComesBack_ItIsLookedForAgain()
    {
        await Add();
        LocalPages.Silent.Add(ToolkitPage);
        var cut = OpenDialog();
        Says(cut, "It is running.");
        LocalPages.Silent.Clear();
        await cut.InvokeAsync(Services.GetRequiredService<WindowFocus>().RaiseReturned);
        cut.WaitForAssertion(() => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Start AI-Toolkit"), PatientWaits.Guard);
    }

    // "Show what it writes" is where "Start" was, and opens an editor.
    [Fact]
    public async Task ADoubleClickOnStart_OpensNothing()
    {
        await Add();
        var cut = OpenDialog();
        Press(cut, "Start AI-Toolkit");
        cut.WaitForAssertion(() => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Show what it writes"), PatientWaits.Guard);
        Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Show what it writes").Click());
        Shell.OpenedTexts.Should().BeEmpty();
    }

    // It got ready between the window's question and the look at the list.
    [Fact]
    public async Task OneThatIsThereWhenTheWindowOpens_IsAskedAgain()
    {
        await Add();
        LocalPages.Answering.Add(ToolkitPage);
        var isFirst = true;
        Toolkit.Before = _ =>
        {
            if (!isFirst) return;
            isFirst = false;
            throw new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit is not running.");
        };
        await GoesOn(OpenDialog());
    }

    // All of them have one address: the one that runs is the one that answers.
    [Fact]
    public async Task AnotherAiToolkitThatStarts_IsWaitedFor()
    {
        await Add();
        var other = await Installations.AddAsync(new Installation("", "Other", ToolkitFolder("Other"), InstallationKind.AiToolkit, null));
        await Installations.StartAsync(other);
        var cut = OpenDialog();
        Says(cut, "Starting AI-Toolkit…");
        LocalPages.Answering.Add(ToolkitPage);
        await GoesOn(cut);
    }

    [Fact]
    public async Task WhenItsFolderIsGone_AnotherOneCanBeChosen()
    {
        await Add();
        Directory.Delete(Path.Combine(Fixture.Other, "Trainer"), recursive: true);
        var cut = OpenDialog();
        Says(cut, "Its folder is not there right now.");
        Shell.PickedFolder = ToolkitFolder("Moved");
        Press(cut, "Choose another folder…");
        Says(cut, "Starting AI-Toolkit…");
        cut.WaitForAssertion(() => Programs.Starts.Should().ContainSingle().Which.Command.Folder.Should().Contain("Moved"), PatientWaits.Guard);
    }

    private Task GoesOn(IRenderedComponent<IComponent> cut) => Wait.Until(() =>
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        return cut.FindAll(".tr-name").Count > 0;
    }, "the window to go on");

    // It answered once, and is too busy now: asking again and again by itself would never end.
    [Fact]
    public async Task OneThatRunsAndDoesNotAnswer_IsNotAskedForEver()
    {
        var id = await Add();
        Programs.Running.Add(id);
        LocalPages.Answering.Add(ToolkitPage);
        await Installations.LookAsync();
        LocalPages.Answering.Clear();
        var cut = OpenDialog();
        Says(cut, "It is running. Asking it…");
        await Wait.Until(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return cut.Find(".ts").TextContent.Contains("It is running, but it does not answer right now.");
        }, "the end of the asking");
        var asked = Asked;
        asked.Should().BeLessThan(10);
        for (var i = 0; i < 5; i++) await Later();
        Asked.Should().Be(asked);

        LocalPages.Answering.Add(ToolkitPage);
        Press(cut, "Try again");
        cut.WaitForAssertion(() => cut.FindAll(".tr-name").Should().NotBeEmpty(), PatientWaits.Guard);
    }

    // It cannot be started while its files are replaced (#169).
    [Fact]
    public async Task OneThatIsBeingUpdated_CannotBeStarted_AndIsOfferedAfterwards()
    {
        var id = await Add();
        var until = new TaskCompletionSource<string>();
        Updater.Run = (_, _) => until.Task;
        var update = Installations.UpdateAsync(id);
        var cut = OpenDialog();
        Says(cut, "It is being updated. It can be started after that.");
        cut.FindAll(".ts button").Should().NotContain(b => b.TextContent.Trim() == "Start AI-Toolkit");

        until.SetResult("It is up to date now.");
        await update;
        Press(cut, "Start AI-Toolkit");
        Says(cut, "Starting AI-Toolkit…");
    }
}
