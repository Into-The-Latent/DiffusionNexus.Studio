namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// Where a sidebar entry sits (owner decision for #44). Train comes first: building datasets is what the app is about.
/// Models holds what is installed and where more comes from; Images the pictures; Create the tools that make something,
/// Recipes first (#49): what was made with a picture, to make it again.
/// </summary>
public enum NavGroup
{
    Train,
    Models,
    Images,
    Create,

    /// <summary>The block at the sidebar's foot: tools and app pages rather than modules.</summary>
    Bottom
}

/// <summary>One sidebar entry.</summary>
/// <param name="Href">Relative, no leading slash (the app's base href is "/"). Empty for a planned entry.</param>
/// <param name="IconSvg">The inner markup of a 24×24 line icon; a constant, never user input.</param>
/// <param name="Planned">Shown dimmed with a "planned" tag, not a link, not in search.</param>
public sealed record NavItem(string Title, string Href, NavGroup Group, string IconSvg, bool Planned = false);

/// <summary>
/// The one list of sidebar entries, in display order. The sidebar and the search both read it, so
/// they cannot disagree. Pages link by URL, never by type: the mockup pages behind some of these
/// routes live in their own folder and nothing here refers to them.
/// </summary>
public static class NavItems
{
    public static IReadOnlyList<NavItem> All { get; } =
    [
        new("Datasets", "datasets", NavGroup.Train, """<path d="M3 7h18M3 12h18M3 17h10"/>"""),
        new("Training", "", NavGroup.Train, """<path d="M4 19V5M4 19h16M8 15l3-4 3 2 5-6"/>""", Planned: true),

        new("LoRA Viewer", "lora-viewer", NavGroup.Models, """<path d="M4 4h16v16H4z"/><path d="M4 9h16M9 9v11"/>"""),
        new("Browse Civitai", "browse-civitai", NavGroup.Models, """<path d="M7 17a4 4 0 0 1-.7-7.9A6 6 0 0 1 17.8 9 4 4 0 0 1 17 17"/><path d="M12 11v10m-3-3 3 3 3-3"/>"""),

        new("Gallery", "gallery", NavGroup.Images, """<rect x="3" y="5" width="18" height="14" rx="2"/><circle cx="9" cy="10" r="2"/><path d="m21 16-5-5-8 8"/>"""),
        new("Image Comparer", "image-comparer", NavGroup.Images, """<path d="M12 3v18M5 7h4v10H5zM15 7h4v10h-4z"/>"""),

        new("Recipes", "recipes", NavGroup.Create, """<path d="M6 3h9l3 3v15H6z"/><path d="M9 10h6M9 14h6M9 18h3"/>"""),
        new("Image Editor", "image-editor", NavGroup.Create, """<path d="M12 20h9"/><path d="M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4Z"/>"""),
        new("Workflows", "workflows", NavGroup.Create, """<circle cx="6" cy="6" r="3"/><circle cx="18" cy="18" r="3"/><path d="M6 9v3a3 3 0 0 0 3 3h6"/>"""),

        new("Engine", "engine", NavGroup.Bottom, """<rect x="7" y="7" width="10" height="10" rx="1.5"/><path d="M10 7V3m4 4V3m-4 18v-4m4 4v-4M7 10H3m4 4H3m18-4h-4m4 4h-4"/>"""),
        new("Installer Manager", "installer-manager", NavGroup.Bottom, """<path d="M21 15V6a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v9"/><path d="M2 19h20M12 7v6m-3-3h6"/>"""),
        new("Updates", "updates", NavGroup.Bottom, """<path d="M12 3v12m0 0 4-4m-4 4-4-4M4 21h16"/>"""),
        new("Settings", "settings", NavGroup.Bottom, """<circle cx="12" cy="12" r="3"/><path d="M12 2v3M12 19v3M2 12h3M19 12h3M4.9 4.9l2.1 2.1M17 17l2.1 2.1M4.9 19.1 7 17M17 7l2.1-2.1"/>"""),
    ];
}
