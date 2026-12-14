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

        await area.InvokeAsync(() => area.Instance.Dropped([@"X:\a.png", @"X:\b"]));

        _dropped.Should().ContainSingle().Which.Should().Equal(@"X:\a.png", @"X:\b");
        area.Markup.Should().Contain("<p>pictures</p>");
    }

    [Fact]
    public async Task Dropped_NothingUsable_RaisesNothing()
    {
        var area = RenderArea();

        await area.InvokeAsync(() => area.Instance.Dropped([]));

        _dropped.Should().BeEmpty();
    }

    [Fact]
    public async Task Dropped_WhileDisabled_RaisesNothing()
    {
        var area = RenderArea(disabled: true);

        await area.InvokeAsync(() => area.Instance.Dropped([@"X:\a.png"]));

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
}
