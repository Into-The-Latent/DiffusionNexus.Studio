using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>The one SFW / NSFW switch: a pill in the header whose menu also holds the start setting.</summary>
public class ContentModeSwitchTests : BunitContext
{
    private readonly FakeContentModeService _mode = new();

    public ContentModeSwitchTests()
    {
        Services.AddSingleton<IContentModeService>(_mode);
    }

    private static AngleSharp.Dom.IElement Item(IRenderedComponent<ContentModeSwitch> cut, string kind, string label) =>
        cut.FindAll($".mode-menu .mi.{kind}").Single(e => e.QuerySelector(".lbl")!.TextContent == label);

    [Theory]
    [InlineData(ContentMode.Sfw, "sfw", "SFW")]
    [InlineData(ContentMode.Nsfw, "nsfw", "NSFW")]
    public void Pill_shows_the_mode(ContentMode mode, string cls, string text)
    {
        _mode.Mode = mode;

        var pill = Render<ContentModeSwitch>().Find("button.content-pill");

        pill.ClassList.Should().Contain(cls);
        pill.TextContent.Trim().Should().Be(text);
        pill.GetAttribute("title").Should().Be("SFW hides NSFW content everywhere in Studio");
    }

    [Fact]
    public void Menu_switches_the_mode_and_closes()
    {
        var cut = Render<ContentModeSwitch>();

        cut.Find("button.content-pill").Click();
        Item(cut, "mode", "NSFW").Click();

        _mode.Mode.Should().Be(ContentMode.Nsfw);
        cut.FindAll(".mode-menu").Should().BeEmpty();
        cut.Find("button.content-pill").TextContent.Trim().Should().Be("NSFW");
    }

    [Fact]
    public void Menu_ticks_the_current_mode_and_start_setting()
    {
        _mode.Mode = ContentMode.Nsfw;
        _mode.StartMode = StartMode.Sfw;
        var cut = Render<ContentModeSwitch>();

        cut.Find("button.content-pill").Click();

        Item(cut, "mode", "NSFW").QuerySelector(".chk").Should().NotBeNull();
        Item(cut, "mode", "SFW").QuerySelector(".chk").Should().BeNull();
        Item(cut, "start", "SFW").QuerySelector(".chk").Should().NotBeNull();
        Item(cut, "start", "As I left it").QuerySelector(".chk").Should().BeNull();
        cut.Find(".mode-menu .mi-head").TextContent.Should().Be("When Studio starts");
    }

    [Fact]
    public void Start_setting_saves_and_keeps_the_menu_open()
    {
        _mode.StartMode = StartMode.Sfw;
        var cut = Render<ContentModeSwitch>();

        cut.Find("button.content-pill").Click();
        Item(cut, "start", "As I left it").Click();

        _mode.StartMode.Should().Be(StartMode.AsLeft);
        cut.FindAll(".mode-menu").Should().HaveCount(1);
    }

    [Fact]
    public void Clicking_outside_closes_the_menu()
    {
        var cut = Render<ContentModeSwitch>();

        cut.Find("button.content-pill").Click();
        cut.Find(".mode-backdrop").Click();

        cut.FindAll(".mode-menu").Should().BeEmpty();
    }

    [Fact]
    public async Task A_change_made_elsewhere_updates_the_pill()
    {
        var cut = Render<ContentModeSwitch>();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => cut.Find("button.content-pill").TextContent.Trim().Should().Be("NSFW"));
    }

    [Fact]
    public void Menu_entries_are_menu_items_for_assistive_tools()
    {
        var cut = Render<ContentModeSwitch>();

        cut.Find("button.content-pill").Click();

        cut.FindAll(".mode-menu .mi").Should().HaveCount(5).And.OnlyContain(e => e.GetAttribute("role") == "menuitem");
    }

    [Fact]
    public void Pill_says_whether_its_menu_is_open()
    {
        var cut = Render<ContentModeSwitch>();
        cut.Find("button.content-pill").GetAttribute("aria-expanded").Should().Be("false");

        cut.Find("button.content-pill").Click();

        cut.Find("button.content-pill").GetAttribute("aria-expanded").Should().Be("true");
    }
}
