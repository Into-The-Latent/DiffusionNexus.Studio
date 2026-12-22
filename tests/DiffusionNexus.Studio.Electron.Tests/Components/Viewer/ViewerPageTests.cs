using Bunit;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Services.Viewer;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Viewer;

/// <summary>The undocked viewer's own page, /viewer/{id}, in a window of its own.</summary>
public class ViewerPageTests : BunitContext
{
    private readonly ViewerSessions _sessions = new();

    public ViewerPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_sessions);
        Services.AddSingleton<IClipboard>(new NullClipboard());
        Services.AddSingleton<DiffusionNexus.Studio.Core.Content.IContentModeService>(new DiffusionNexus.Studio.Electron.Tests.Support.FakeContentModeService());
    }

    private ViewerSession Open()
    {
        var items = Enumerable.Range(1, 3).Select(i => (IViewerItem)new ViewerSessionTests.Item($"img_{i}")).ToList();
        return _sessions.Create(items, items[0], Destinations.SendTo);
    }

    [Fact]
    public void Viewer_page_shows_the_session_undocked()
    {
        var session = Open();

        var cut = Render<ViewerPage>(p => p.Add(v => v.Id, session.Id));

        cut.Find("button.viewer-dock").TextContent.Should().Be("⧉ Dock");
        cut.FindAll("button.viewer-undock").Should().BeEmpty();
        cut.Find(".viewer-count").TextContent.Should().Be("1 / 3");
    }

    [Fact]
    public void Unknown_viewer_says_it_is_closed()
    {
        var cut = Render<ViewerPage>(p => p.Add(v => v.Id, Guid.NewGuid()));

        cut.Find("p.viewer-gone").TextContent.Should().Be("This viewer is closed");
    }

    [Fact]
    public async Task Viewer_page_follows_a_closed_session()
    {
        var session = Open();
        var cut = Render<ViewerPage>(p => p.Add(v => v.Id, session.Id));

        await cut.InvokeAsync(session.Close);

        cut.WaitForAssertion(() => cut.Find("p.viewer-gone").TextContent.Should().Be("This viewer is closed"));
    }

    [Fact]
    public async Task Null_host_is_unavailable_and_does_nothing()
    {
        var host = new NullViewerWindowHost();
        var session = Open();

        host.IsAvailable.Should().BeFalse();
        await host.OpenAsync(session);
        await host.CloseAsync(session);
        session.IsClosed.Should().BeFalse();
    }
}
