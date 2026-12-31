using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;

/// <summary>What a program writes (#166).</summary>
public sealed class ProgramOutputPageTests : InstallationsContext
{
    private IRenderedComponent<ProgramOutputPage> Page(string id)
    {
        var cut = Render<ProgramOutputPage>(p => p.Add(x => x.Id, id));
        cut.WaitForState(() => cut.FindAll(".im-loading").Count == 0, PatientWaits.Guard);
        return cut;
    }

    [Fact]
    public async Task ItShowsTheEnd_AndGoesOnWhileTheProgramRuns()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        var cut = Page(id);
        cut.Find("h1").TextContent.Should().Be("Comfy");
        cut.Find(".in-output").TextContent.Should().Be("one");

        File.AppendAllText(Sut.OutputFileOf(id)!, "two\n");
        await Wait.Until(() =>
        {
            Clock.Advance(ProgramOutputPage.Every);
            return cut.Find(".in-output").TextContent.Contains("two");
        }, "the new line");

        await Click(cut, "Open the whole file");
        Desktop.OpenedTexts.Should().Equal(Sut.OutputFileOf(id));
        await Click(cut, "Copy");
        Clipboard.Copied.Single().Should().EndWith("two");
    }

    // It may name anything: a prompt, a file, a training.
    [Fact]
    public async Task InSfwMode_ItIsClosed_UntilAsked_AndAgainAfterASwitch()
    {
        var id = await AddComfy();
        Programs.Writes = "a very naughty prompt";
        await Sut.StartAsync(id);
        Mode.Mode = ContentMode.Sfw;
        var cut = Page(id);
        cut.Markup.Should().NotContain("naughty");
        cut.FindAll("button").Select(b => b.TextContent.Trim()).Should().Equal("Show it");

        await Click(cut, "Show it");
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("naughty"), PatientWaits.Guard);
        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Nsfw));
        cut.Markup.Should().Contain("naughty");
        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Sfw));
        cut.Markup.Should().NotContain("naughty");
    }

    [Fact]
    public async Task WithoutAnything_ItSaysSo()
    {
        var id = await AddComfy();
        Page(id).Find(".im-empty").TextContent.Should().Be("It has not written anything yet.");
        Page("nobody").Find(".im-empty").TextContent.Should().Be("This program is not in the list any more.");
        Page("nobody").Find(".im-back").GetAttribute("href").Should().Be("installer-manager");
    }
}
