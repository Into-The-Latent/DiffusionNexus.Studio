using Bunit;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Training;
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
            if (!LocalPages.Answering.Contains(ToolkitPage)) throw new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit is not running.");
        };
    }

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
    private static void Press(IRenderedComponent<IComponent> cut, string text)
    {
        cut.WaitForAssertion(() => cut.FindAll("button").Should().ContainSingle(b => b.TextContent.Trim() == text), PatientWaits.Guard);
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
        await Later();
        cut.WaitForAssertion(() => cut.FindAll(".ts").Should().BeEmpty(), PatientWaits.Guard);
        cut.Find(".tr-name").GetAttribute("value").Should().Be("my_name");
        cut.FindAll(".dlg .dlg-error").Select(e => e.TextContent.Trim()).Should().OnlyContain(t => t.Length == 0);
    }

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
        Says(cut, "It is running, but it does not answer right now.");
        var asked = Toolkit.Calls.Count;
        for (var i = 0; i < 5; i++) await Later();
        Toolkit.Calls.Count.Should().Be(asked);

        LocalPages.Answering.Add(ToolkitPage);
        Press(cut, "Try again");
        cut.WaitForAssertion(() => cut.FindAll(".tr-name").Should().NotBeEmpty(), PatientWaits.Guard);
    }
}
