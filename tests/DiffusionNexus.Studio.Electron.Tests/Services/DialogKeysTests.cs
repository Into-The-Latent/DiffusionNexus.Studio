using System.Text.Json;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// Tab in a dialog (<c>dnShell.openDialog</c>, which every dialog uses): the focus never leaves it, or the next key would change the page behind it (#164). The
/// script is run in plain Node on a stand-in for the page; what a real browser does by itself (<c>Browser</c>) is not in it.
/// </summary>
public class DialogKeysTests
{
    private static readonly object[] Radios =
    [
        new { id = "without", type = "radio", name = "pick" }, new { id = "selected", type = "radio", name = "pick", disabled = true },
        new { id = "all", type = "radio", name = "pick", @checked = true }, new { id = "text" }, new { id = "go", type = "button" }
    ];

    // Two groups with one name each: what is chosen in the one says nothing about the other.
    private static readonly object[] TwoGroups =
    [
        new { id = "zip", type = "radio", name = "where" }, new { id = "folder", type = "radio", name = "where", @checked = true },
        new { id = "keep", type = "radio", name = "there", @checked = true }, new { id = "replace", type = "radio", name = "there" }
    ];

    private static readonly object[] NoneChosen = [new { id = "one", type = "radio", name = "pick" }, new { id = "two", type = "radio", name = "pick" }, new { id = "go", type = "button" }];

    private static readonly object[] List = [new { id = "name" }, new { id = "list", stop = true }, new { id = "go", type = "button" }];

    private static readonly object[] ListAtTheEnds = [new { id = "above", stop = true }, new { id = "name" }, new { id = "below", stop = true }];

    private static Task<Pressed> PressAsync(object[] fields, string focus, bool shift, bool goes = false) =>
        NodeScript.RunAsync<Pressed>(Path.Combine("Shell", "run-dialog-keys.js"), AppContext.BaseDirectory,
            Path.Combine(StartUpScreenTests.FindProjectFolder(), "wwwroot", "shell.js"), JsonSerializer.Serialize(new { fields, focus, shift, goes }));

    private sealed record Pressed(string First, bool Browser, string Focused);

    [Theory]
    [InlineData("all", true, "go")] // the browser has one stop for the whole group, so before it there is nothing
    [InlineData("go", false, "all")]
    [InlineData("text", true, null)]
    [InlineData("all", false, null)]
    public async Task AGroupOfRadios_IsOneStop(string focus, bool shift, string? to) => Check(await PressAsync(Radios, focus, shift), "all", focus, to);

    [Theory]
    [InlineData("folder", true, "keep")]
    [InlineData("folder", false, null)]
    [InlineData("keep", false, "folder")]
    public async Task TwoGroups_AreTwoStops(string focus, bool shift, string? to) => Check(await PressAsync(TwoGroups, focus, shift), "folder", focus, to);

    // As long as nothing is chosen the first one is the way in, chosen or not.
    [Fact]
    public async Task AGroupWithNothingChosen_CanBeReached() => Check(await PressAsync(NoneChosen, "go", false), "one", "go", "one");

    [Theory]
    [InlineData("list", true, null)]
    [InlineData("list", false, null)]
    [InlineData("name", true, "go")]
    [InlineData("go", false, "name")]
    [InlineData("dialog", true, "go")]
    public async Task AListThatScrolls_IsPassedBothWays(string focus, bool shift, string? to) => Check(await PressAsync(List, focus, shift), "name", focus, to);

    [Theory]
    [InlineData("above", true, "name")]
    [InlineData("above", false, null)]
    [InlineData("below", false, "name")]
    [InlineData("below", true, null)]
    public async Task AListAtAnEnd_IsNoWayOut(string focus, bool shift, string? to) => Check(await PressAsync(ListAtTheEnds, focus, shift), "name", focus, to);

    // A button that is gone after its own click. Without the focus inside neither Esc nor Tab reaches the dialog (#166).
    [Fact]
    public async Task WhenWhatHadTheFocusGoes_TheDialogHasIt() => (await PressAsync(NoneChosen, "go", shift: false, goes: true)).Focused.Should().Be("dialog");

    // to: null leaves it to the browser, which has a field of the dialog that way.
    private static void Check(Pressed pressed, string first, string focus, string? to) => pressed.Should().Be(new Pressed(first, to is null, to ?? focus));
}
