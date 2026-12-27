using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>The one list of sidebar entries; the sidebar and the search both read it.</summary>
public class NavItemsTests
{
    [Fact]
    public void NavItems_are_in_the_decided_order()
    {
        NavItems.All.Select(i => (i.Title, i.Href, i.Group)).Should().Equal(
            ("Datasets", "datasets", NavGroup.Train),
            ("Training", "", NavGroup.Train),
            ("LoRA Viewer", "lora-viewer", NavGroup.Models),
            ("Browse Civitai", "browse-civitai", NavGroup.Models),
            ("Gallery", "gallery", NavGroup.Images),
            ("Image Comparer", "image-comparer", NavGroup.Images),
            ("Recipes", "recipes", NavGroup.Create),
            ("Image Editor", "image-editor", NavGroup.Create),
            ("Workflows", "workflows", NavGroup.Create),
            ("Engine", "engine", NavGroup.Bottom),
            ("Installer Manager", "installer-manager", NavGroup.Bottom),
            ("Updates", "updates", NavGroup.Bottom),
            ("Settings", "settings", NavGroup.Bottom));
    }

    [Fact]
    public void Only_Training_is_planned()
    {
        NavItems.All.Where(i => i.Planned).Select(i => i.Title).Should().Equal("Training");
    }

    [Fact]
    public void Every_entry_has_an_icon()
    {
        NavItems.All.Should().OnlyContain(i => !string.IsNullOrWhiteSpace(i.IconSvg));
    }
}
