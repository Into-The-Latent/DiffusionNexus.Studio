using Bunit;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.LoraViewer;

/// <summary>
/// The LoRA Viewer's base-model filter on its own: one button with a count, a panel with a search box and a tick list.
/// The page owns the selection; these tests hand it in and record what the filter reports.
/// </summary>
public class BaseModelFilterTests : BunitContext
{
    private static readonly string[] Options = ["Flux.1 D", "Illustrious", "Pony", "SDXL 1.0", "Unknown"];

    private readonly List<string> _toggled = [];
    private int _cleared;
    private int _saved;

    public BaseModelFilterTests()
    {
        // The search box takes the focus when the panel opens.
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<BaseModelFilter> RenderFilter(params string[] selected) =>
        Render<BaseModelFilter>(p => p
            .Add(c => c.Options, (IReadOnlyList<string>)Options)
            .Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>(selected, StringComparer.Ordinal))
            .Add(c => c.OnToggle, name => _toggled.Add(name))
            .Add(c => c.OnClear, () => _cleared++));

    // With the save's state as the page hands it in.
    private IRenderedComponent<BaseModelFilter> RenderFilter(bool isSaved, bool saveFailed, params string[] selected) =>
        Render<BaseModelFilter>(p => p
            .Add(c => c.Options, (IReadOnlyList<string>)Options)
            .Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>(selected, StringComparer.Ordinal))
            .Add(c => c.OnToggle, name => _toggled.Add(name))
            .Add(c => c.OnClear, () => _cleared++)
            .Add(c => c.IsSaved, isSaved)
            .Add(c => c.SaveFailed, saveFailed)
            .Add(c => c.OnSave, () => _saved++));

    private static AngleSharp.Dom.IElement SaveButton(IRenderedComponent<BaseModelFilter> cut) => cut.Find(".bmf-foot button.bmf-save");

    private static AngleSharp.Dom.IElement SaveNote(IRenderedComponent<BaseModelFilter> cut) => cut.Find(".bmf-foot .bmf-saved");

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<BaseModelFilter> cut) => cut.Find("button.bmf-btn");

    private static IReadOnlyList<string> Rows(IRenderedComponent<BaseModelFilter> cut) =>
        [.. cut.FindAll(".bmf-item span").Select(s => s.TextContent.Trim())];

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<BaseModelFilter> cut, string name) =>
        cut.FindAll(".bmf-item").Single(r => r.QuerySelector("span")!.TextContent.Trim() == name);

    private static IReadOnlyList<string> Ticked(IRenderedComponent<BaseModelFilter> cut) =>
        [.. cut.FindAll(".bmf-item").Where(r => r.QuerySelector("input")!.HasAttribute("checked")).Select(r => r.QuerySelector("span")!.TextContent.Trim())];

    private static string? Search(IRenderedComponent<BaseModelFilter> cut) => cut.Find("input.bmf-search").GetAttribute("value");

    // The id of the button's element reference. Read before the first click: bunit writes it into the markup of the
    // first render only.
    private static string ButtonReferenceId(IRenderedComponent<BaseModelFilter> cut)
    {
        var id = Button(cut).GetAttribute("blazor:elementreference");
        id.Should().NotBeNullOrEmpty();
        return id!;
    }

    // Which element the n-th focus call went to.
    private string FocusedId(int call) =>
        ((Microsoft.AspNetCore.Components.ElementReference)JSInterop.Invocations["Blazor._internal.domWrapper.focus"][call].Arguments[0]!).Id;

    [Fact]
    public void ClosedAtFirst_TheButtonSaysBaseModel_WithoutACount()
    {
        var cut = RenderFilter();

        cut.FindAll(".bmf-panel").Should().BeEmpty();
        cut.FindAll(".bmf-backdrop").Should().BeEmpty();
        Button(cut).TextContent.Should().Contain("Base Model");
        Button(cut).GetAttribute("aria-expanded").Should().Be("false");
        Button(cut).GetAttribute("aria-haspopup").Should().Be("dialog");
        Button(cut).GetAttribute("title").Should().Be("Filter by base model");
        Button(cut).GetAttribute("aria-label").Should().Be("Base Model");
        cut.Find(".bmf-caret").GetAttribute("aria-hidden").Should().Be("true");
        Button(cut).ClassList.Should().NotContain("on");
        cut.FindAll(".bmf-count").Should().BeEmpty();
    }

    [Fact]
    public void TwoSelected_TheButtonShowsTwo_AndIsOn()
    {
        var cut = RenderFilter("Pony", "SDXL 1.0");

        cut.Find(".bmf-count").TextContent.Should().Be("2");
        Button(cut).ClassList.Should().Contain("on");

        // Read out, the bare number would mean nothing.
        Button(cut).GetAttribute("aria-label").Should().Be("Base Model, 2 selected");
    }

    [Fact]
    public void ASelectedNameThatIsNotAnOption_DoesNotCount()
    {
        var cut = RenderFilter("Pony", "Hunyuan Video");

        cut.Find(".bmf-count").TextContent.Should().Be("1");

        Button(cut).Click();
        cut.Find(".bmf-sel").TextContent.Should().Be("1 of 5 selected");
    }

    [Fact]
    public void Opening_ListsTheOptionsInOrder_WithTheSelectedOnesTicked()
    {
        var cut = RenderFilter("Pony", "Unknown");

        Button(cut).Click();

        Button(cut).GetAttribute("aria-expanded").Should().Be("true");
        var panel = cut.Find(".bmf-panel");
        panel.GetAttribute("role").Should().Be("dialog");
        panel.GetAttribute("aria-label").Should().Be("Filter by base model");
        Rows(cut).Should().Equal(Options);
        Ticked(cut).Should().Equal("Pony", "Unknown");
        Row(cut, "Pony").ClassList.Should().Contain("on");
        Row(cut, "Flux.1 D").ClassList.Should().NotContain("on");
        Search(cut).Should().BeNullOrEmpty();
        cut.Find("input.bmf-search").GetAttribute("placeholder").Should().Be("Search base models");
    }

    [Fact]
    public void Opening_PutsTheFocusInTheSearchBox()
    {
        var cut = RenderFilter();

        Button(cut).Click();

        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().ContainSingle()
            .Which.Arguments[0].ShouldBeElementReferenceTo(cut.Find("input.bmf-search"));
    }

    [Fact]
    public void Search_NarrowsTheList_CaseAndSurroundingSpacesIgnored()
    {
        var cut = RenderFilter();
        Button(cut).Click();

        cut.Find("input.bmf-search").Input("  sDxL ");
        Rows(cut).Should().Equal("SDXL 1.0");

        cut.Find("input.bmf-search").Input("o");
        Rows(cut).Should().Equal("Illustrious", "Pony", "Unknown");

        cut.Find("input.bmf-search").Input("Chroma");
        Rows(cut).Should().BeEmpty();
        cut.Find(".bmf-none").TextContent.Should().Be("No base model matches");

        cut.Find("input.bmf-search").Input("");
        Rows(cut).Should().Equal(Options);
        cut.FindAll(".bmf-none").Should().BeEmpty();
    }

    [Fact]
    public void ARowClick_RaisesOnToggle_AndThePanelStaysOpenWithItsSearch()
    {
        var cut = RenderFilter();
        Button(cut).Click();
        cut.Find("input.bmf-search").Input("pon");

        Row(cut, "Pony").QuerySelector("input")!.Change(true);

        _toggled.Should().Equal("Pony");
        cut.FindAll(".bmf-panel").Should().ContainSingle();
        Search(cut).Should().Be("pon");
        Rows(cut).Should().Equal("Pony");
    }

    [Fact]
    public void ThePanel_AlwaysSaysHowManyAreSelected_AndUnselectAllIsOffForNone()
    {
        var cut = RenderFilter();
        Button(cut).Click();

        // The owner missed the number while nothing was ticked (2026-12-12): it is said for none too.
        cut.Find(".bmf-sel").TextContent.Should().Be("0 of 5 selected");
        cut.Find(".bmf-sel").ClassList.Should().NotContain("on");
        cut.Find(".bmf-clear").TextContent.Should().Be("Unselect all");
        cut.Find(".bmf-clear").HasAttribute("disabled").Should().BeTrue();

        cut.Render(p => p.Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>(["Pony", "SDXL 1.0"])));

        cut.Find(".bmf-sel").TextContent.Should().Be("2 of 5 selected");
        cut.Find(".bmf-sel").ClassList.Should().Contain("on");
        cut.Find(".bmf-clear").HasAttribute("disabled").Should().BeFalse();
    }

    private static AngleSharp.Dom.IElement OnlySelected(IRenderedComponent<BaseModelFilter> cut) => cut.Find(".bmf-only input");

    [Fact]
    public void ShowOnlySelected_ListsTheTickedOnesInOrder_AndTheSearchNarrowsThem()
    {
        var cut = RenderFilter("Unknown", "Illustrious", "Pony");
        Button(cut).Click();
        cut.Find(".bmf-only").TextContent.Trim().Should().Be("Show only selected");
        OnlySelected(cut).HasAttribute("checked").Should().BeFalse();

        OnlySelected(cut).Change(true);

        Rows(cut).Should().Equal("Illustrious", "Pony", "Unknown");
        Ticked(cut).Should().Equal("Illustrious", "Pony", "Unknown");
        OnlySelected(cut).HasAttribute("checked").Should().BeTrue();

        // Together with the search; a name that is not selected is not found.
        cut.Find("input.bmf-search").Input("o");
        Rows(cut).Should().Equal("Illustrious", "Pony", "Unknown");
        cut.Find("input.bmf-search").Input("pon");
        Rows(cut).Should().Equal("Pony");
        cut.Find("input.bmf-search").Input("flux");
        Rows(cut).Should().BeEmpty();
        // Flux.1 D exists, it is only not selected: the line says so.
        cut.Find(".bmf-none").TextContent.Should().Be("No selected base model matches");

        // Off again: the search still applies, now to the whole list.
        OnlySelected(cut).Change(false);
        Rows(cut).Should().Equal("Flux.1 D");
        cut.Find("input.bmf-search").Input("");
        Rows(cut).Should().Equal(Options);
    }

    // Review of the switch: the row that leaves takes the keyboard focus with it, and "Unselect all" is disabled the
    // moment it worked. Esc is heard on the panel only, so the focus goes to the search box.
    [Fact]
    public void ShowOnlySelected_ARowThatLeaves_AndUnselectAll_PutTheFocusInTheSearchBox()
    {
        var cut = RenderFilter("Illustrious", "Pony");
        Button(cut).Click();
        // The opening focused the search box: the later calls must go to the same element.
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().ContainSingle();

        // A row unticked with the switch off stays where it is, with its focus: nothing is focused.
        Row(cut, "Pony").QuerySelector("input")!.Change(false);
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().ContainSingle();

        OnlySelected(cut).Change(true);
        Row(cut, "Pony").QuerySelector("input")!.Change(false);
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().HaveCount(2);
        FocusedId(1).Should().Be(FocusedId(0));

        cut.Find(".bmf-clear").Click();
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().HaveCount(3);
        FocusedId(2).Should().Be(FocusedId(0));
    }

    // Review of the switch: its click can still arrive after the last tick went.
    [Fact]
    public void ShowOnlySelected_AClickThatArrivesWithNothingSelected_StaysOff()
    {
        var cut = RenderFilter();
        Button(cut).Click();

        OnlySelected(cut).Change(true);

        OnlySelected(cut).HasAttribute("checked").Should().BeFalse();
        Rows(cut).Should().Equal(Options);
    }

    [Fact]
    public void ShowOnlySelected_ARowUnticked_LeavesTheList()
    {
        var cut = RenderFilter("Illustrious", "Pony");
        Button(cut).Click();
        OnlySelected(cut).Change(true);

        Row(cut, "Pony").QuerySelector("input")!.Change(false);
        _toggled.Should().Equal("Pony");

        // The page takes it out of the selection.
        cut.Render(p => p.Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>(["Illustrious"])));

        Rows(cut).Should().Equal("Illustrious");
        cut.Find(".bmf-sel").TextContent.Should().Be("1 of 5 selected");
    }

    [Fact]
    public void ShowOnlySelected_IsOffForNone_AndGoesOffWithTheLastTick()
    {
        var cut = RenderFilter();
        Button(cut).Click();

        // Nothing selected: it would be an empty list.
        OnlySelected(cut).HasAttribute("disabled").Should().BeTrue();
        cut.Find(".bmf-only").ClassList.Should().Contain("off");

        cut.Render(p => p.Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>(["Pony"])));
        OnlySelected(cut).HasAttribute("disabled").Should().BeFalse();
        cut.Find(".bmf-only").ClassList.Should().NotContain("off");
        OnlySelected(cut).Change(true);
        Rows(cut).Should().Equal("Pony");

        // "Unselect all" (or the last untick): the whole list again, and the switch is off.
        cut.Render(p => p.Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>()));
        Rows(cut).Should().Equal(Options);
        OnlySelected(cut).HasAttribute("checked").Should().BeFalse();
        OnlySelected(cut).HasAttribute("disabled").Should().BeTrue();

        // It does not come back on by itself with the next tick.
        cut.Render(p => p.Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>(["SDXL 1.0"])));
        Rows(cut).Should().Equal(Options);
        OnlySelected(cut).HasAttribute("checked").Should().BeFalse();
    }

    [Fact]
    public void ShowOnlySelected_IsOffAgain_AfterThePanelClosed()
    {
        var cut = RenderFilter("Pony");
        Button(cut).Click();
        OnlySelected(cut).Change(true);
        Rows(cut).Should().Equal("Pony");

        cut.Find(".bmf-backdrop").Click();
        Button(cut).Click();

        OnlySelected(cut).HasAttribute("checked").Should().BeFalse();
        Rows(cut).Should().Equal(Options);
    }

    [Fact]
    public void UnselectAll_RaisesOnClear_AndThePanelStaysOpenWithItsSearch()
    {
        var cut = RenderFilter("Pony");
        Button(cut).Click();
        cut.Find("input.bmf-search").Input("p");

        cut.Find(".bmf-clear").Click();

        _cleared.Should().Be(1);
        _toggled.Should().BeEmpty();
        cut.FindAll(".bmf-panel").Should().ContainSingle();
        Search(cut).Should().Be("p");
    }

    [Fact]
    public void TheButton_ClosesAnOpenPanel()
    {
        var cut = RenderFilter();
        Button(cut).Click();

        Button(cut).Click();

        cut.FindAll(".bmf-panel").Should().BeEmpty();
        Button(cut).GetAttribute("aria-expanded").Should().Be("false");

        // The button was clicked: it has the focus already, nothing is focused again.
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().ContainSingle();
    }

    [Fact]
    public void TheBackdrop_Closes_AndTheNextOpeningShowsTheFullList()
    {
        var cut = RenderFilter();
        var button = ButtonReferenceId(cut);
        Button(cut).Click();
        cut.Find("input.bmf-search").Input("flux");
        Rows(cut).Should().Equal("Flux.1 D");

        cut.Find(".bmf-backdrop").Click();

        cut.FindAll(".bmf-panel").Should().BeEmpty();
        cut.FindAll(".bmf-backdrop").Should().BeEmpty();

        // The search box went with the panel: the keyboard goes back to the button.
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().HaveCount(2);
        FocusedId(1).Should().Be(button);

        Button(cut).Click();
        Search(cut).Should().BeNullOrEmpty();
        Rows(cut).Should().Equal(Options);
    }

    [Fact]
    public void Escape_Closes_AndTheNextOpeningShowsTheFullList()
    {
        var cut = RenderFilter();
        var button = ButtonReferenceId(cut);
        Button(cut).Click();
        cut.Find("input.bmf-search").Input("flux");

        // The keys are pressed where the focus is, in the search box, and reach the panel from there. Another key
        // does nothing.
        cut.Find("input.bmf-search").KeyDown(new KeyboardEventArgs { Key = "a" });
        cut.FindAll(".bmf-panel").Should().ContainSingle();

        cut.Find("input.bmf-search").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        cut.FindAll(".bmf-panel").Should().BeEmpty();
        Button(cut).GetAttribute("aria-expanded").Should().Be("false");

        // The search box went with the panel: the keyboard goes back to the button.
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().HaveCount(2);
        FocusedId(1).Should().Be(button);

        Button(cut).Click();
        Search(cut).Should().BeNullOrEmpty();
        Rows(cut).Should().Equal(Options);

        // The search box again, once.
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().HaveCount(3);
    }

    // ---------- "Save filter" (owner, 2026-12-12: saved with a button, as in the old app) ----------

    [Fact]
    public void Footer_SavedWithASelection_SaysSavedFilter_AndTheButtonIsOff()
    {
        var cut = RenderFilter(isSaved: true, saveFailed: false, "Pony", "SDXL 1.0");
        Button(cut).Click();

        SaveNote(cut).TextContent.Trim().Should().Be("Saved filter");
        SaveNote(cut).ClassList.Should().NotContain("err");
        SaveNote(cut).GetAttribute("aria-live").Should().Be("polite");
        SaveButton(cut).TextContent.Trim().Should().Be("Save filter");
        SaveButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveButton(cut).GetAttribute("title").Should().Be("The LoRA Viewer opens with the saved filter next time");

        // The header's button keeps its count only.
        cut.Find(".bmf-count").TextContent.Should().Be("2");
        Button(cut).TextContent.Should().NotContain("Saved");
    }

    [Fact]
    public void Footer_NotSaved_HasNoNote_AndTheButtonIsOn()
    {
        var cut = RenderFilter(isSaved: false, saveFailed: false, "Pony");
        Button(cut).Click();

        SaveNote(cut).TextContent.Trim().Should().BeEmpty();
        SaveButton(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Footer_NothingSavedAndNothingTicked_HasNoNote_AndTheButtonIsOff()
    {
        var cut = RenderFilter(isSaved: true, saveFailed: false);
        Button(cut).Click();

        SaveNote(cut).TextContent.Trim().Should().BeEmpty();
        SaveButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    // A saved filter exists and the user unticked everything: saving then removes it.
    [Fact]
    public void Footer_NothingTickedButNotSaved_TheButtonIsOn()
    {
        var cut = RenderFilter(isSaved: false, saveFailed: false);
        Button(cut).Click();

        SaveNote(cut).TextContent.Trim().Should().BeEmpty();
        SaveButton(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Footer_SaveFailed_SaysSo_AndTheButtonStaysOn()
    {
        var cut = RenderFilter(isSaved: false, saveFailed: true, "Pony");
        Button(cut).Click();

        SaveNote(cut).TextContent.Trim().Should().Be("Could not save the filter");
        SaveNote(cut).ClassList.Should().Contain("err");
        SaveButton(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // Review round 1: a save failed, then the ticks became the saved filter again (a mode switch). Nothing is left to
    // save, so the failure is no longer news.
    [Fact]
    public void Footer_SaveFailedButSavedAgain_ShowsNoFailure()
    {
        var cut = RenderFilter(isSaved: true, saveFailed: true, "Pony");
        Button(cut).Click();

        SaveNote(cut).TextContent.Trim().Should().Be("Saved filter");
        SaveNote(cut).ClassList.Should().NotContain("err");
        SaveButton(cut).HasAttribute("disabled").Should().BeTrue();

        cut.Render(p => p.Add(c => c.Selected, (IReadOnlySet<string>)new HashSet<string>()));

        SaveNote(cut).TextContent.Trim().Should().BeEmpty();
        SaveNote(cut).ClassList.Should().NotContain("err");
    }

    [Fact]
    public void Footer_IsUnderTheNoMatchLine_TooWhenTheSearchFindsNothing()
    {
        var cut = RenderFilter(isSaved: false, saveFailed: false, "Pony");
        Button(cut).Click();

        cut.Find("input.bmf-search").Input("Chroma");

        cut.FindAll(".bmf-none").Should().ContainSingle();
        cut.Find(".bmf-panel").Children.Last().ClassList.Should().Contain("bmf-foot");
        SaveButton(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void SaveFilter_RaisesOnSaveOnce_AndThePanelStaysOpenWithItsSearchAndSwitch()
    {
        var cut = RenderFilter(isSaved: false, saveFailed: false, "Pony", "SDXL 1.0");
        Button(cut).Click();
        cut.Find(".bmf-only input").Change(true);
        cut.Find("input.bmf-search").Input("pon");

        SaveButton(cut).Click();

        _saved.Should().Be(1);
        _toggled.Should().BeEmpty();
        _cleared.Should().Be(0);
        cut.FindAll(".bmf-panel").Should().ContainSingle();
        Search(cut).Should().Be("pon");
        cut.Find(".bmf-only input").HasAttribute("checked").Should().BeTrue();
        Rows(cut).Should().Equal("Pony");
    }

    // The button is disabled the moment the save worked, and a disabled button holds no focus: Esc must still reach the
    // panel, so the focus goes to the search box.
    [Fact]
    public void SaveFilter_PutsTheFocusInTheSearchBox()
    {
        var cut = RenderFilter(isSaved: false, saveFailed: false, "Pony");
        Button(cut).Click();
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().ContainSingle();

        SaveButton(cut).Click();

        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().HaveCount(2);
        FocusedId(1).Should().Be(FocusedId(0));
    }
}
