using Bunit;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>The window that helps with a trigger word (#201).</summary>
public class TriggerHelpTests : BunitContext
{
    private readonly List<string> _used = [];
    private int _closed;

    public TriggerHelpTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<TriggerHelp> Help(string word = "", LoraKind? kind = LoraKind.Character) => Render<TriggerHelp>(p => p.Add(h => h.Kind, kind).Add(h => h.Word, word).Add(h => h.OnUse, _used.Add).Add(h => h.OnClose, () => _closed++));

    [Fact]
    public void AWordThatIsTyped_IsUsed_WithoutTheBlanksAroundIt()
    {
        var cut = Help("ohwx");
        cut.Find("input[value=Word]").HasAttribute("checked").Should().BeTrue();
        cut.Find(".tw-word").GetAttribute("value").Should().Be("ohwx");

        cut.Find(".tw-word").Input(" lenavaro ");
        cut.Find(".dlg-go").Click();

        _used.Should().Equal("lenavaro");
    }

    [Fact]
    public void TheAdvice_FollowsEveryKey_AndRefusesNothing()
    {
        var cut = Help();

        cut.Find(".tw-word").Input("woman");

        cut.Find(".tw-advice").ClassList.Should().Contain("doubt");
        cut.Find(".tw-advice").TextContent.Should().Contain("a word the model knows already");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse();
        cut.Find(".dlg-go").Click();
        _used.Should().Equal("woman");
    }

    // A word and "None" at once would be two answers.
    [Fact]
    public void None_TurnsTheBoxOff_AndGivesAnEmptyWord_AndTheWordComesBack()
    {
        var cut = Help("ohwx");

        cut.Find("input[value=None]").Change("None");
        cut.Find(".tw-word").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".tw-word").GetAttribute("value").Should().BeNullOrEmpty();

        cut.Find("input[value=Word]").Change("Word");
        cut.Find(".tw-word").GetAttribute("value").Should().Be("ohwx");

        cut.Find("input[value=None]").Change("None");
        cut.Find(".dlg-go").Click();
        _used.Should().Equal("");
    }

    // Else a click on "Use it" would say "none" to somebody who chose a name and typed nothing.
    [Fact]
    public void WithoutAWord_ThereIsNothingToUse()
    {
        var cut = Help();

        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".tw-word").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        _used.Should().BeEmpty();
    }

    [Fact]
    public void Enter_UsesIt_AndEscClosesWithoutAWord()
    {
        var cut = Help();
        cut.Find(".tw-word").Input("Lena Varo");

        cut.Find(".dlg").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        (_used.Count, _closed).Should().Be((0, 1));

        cut.Find(".tw-word").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        _used.Should().Equal("Lena Varo");
    }

    [Fact]
    public void WhoHasSaidThatThereIsNone_FindsThat()
    {
        var cut = Render<TriggerHelp>(p => p.Add(h => h.Kind, LoraKind.Character).Add(h => h.Word, "").Add(h => h.IsNone, true).Add(h => h.OnUse, _used.Add).Add(h => h.OnClose, () => _closed++));

        cut.Find("input[value=None]").HasAttribute("checked").Should().BeTrue();
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse();
    }
}
