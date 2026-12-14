using Bunit;
using DiffusionNexus.Studio.Electron.Components.Shared;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Shared;

/// <summary>The part of a page files can be dropped on: shell.js hands over the paths, the page gets them as a list.</summary>
public class DropAreaTests : BunitContext
{
    private readonly List<IReadOnlyList<string>> _dropped = [];

    private IRenderedComponent<DropArea> RenderArea(bool disabled = false)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<DropArea>(p => p
            .Add(d => d.Disabled, disabled)
            .Add(d => d.OnPaths, (IReadOnlyList<string> paths) => _dropped.Add(paths))
            .AddChildContent("<p>pictures</p>"));
    }

    [Fact]
    public async Task Dropped_HandsThePathsToThePage()
    {
        var area = RenderArea();

        await area.InvokeAsync(() => area.Instance.Dropped([@"X:\a.png", @"X:\b"], last: true));

        _dropped.Should().ContainSingle().Which.Should().Equal(@"X:\a.png", @"X:\b");
        area.Markup.Should().Contain("<p>pictures</p>");
    }

    [Fact]
    public async Task Dropped_NothingUsable_RaisesNothing()
    {
        var area = RenderArea();

        await area.InvokeAsync(() => area.Instance.Dropped([], last: true));

        _dropped.Should().BeEmpty();
    }

    [Fact]
    public async Task Dropped_WhileDisabled_RaisesNothing()
    {
        var area = RenderArea(disabled: true);

        await area.InvokeAsync(() => area.Instance.Dropped([@"X:\a.png"], last: true));

        _dropped.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispose_LetsGoOfTheElement()
    {
        RenderArea();
        JSInterop.VerifyInvoke("dnShell.registerDrop");

        await DisposeComponentsAsync();

        JSInterop.VerifyInvoke("dnShell.unregisterDrop");
    }

    // Review round 1: one message holds 32 KB, and a few hundred paths are more. shell.js sends them in parts.
    [Fact]
    public async Task Dropped_InParts_IsOneDrop()
    {
        var area = RenderArea();

        await area.InvokeAsync(() => area.Instance.Dropped([@"X:\a.png", @"X:\b.png"], last: false));
        _dropped.Should().BeEmpty();
        await area.InvokeAsync(() => area.Instance.Dropped([@"X:\c.png"], last: true));
        await area.InvokeAsync(() => area.Instance.Dropped([@"X:\d.png"], last: true));

        _dropped.Select(d => string.Join("|", d)).Should().Equal(@"X:\a.png|X:\b.png|X:\c.png", @"X:\d.png");
    }
}
