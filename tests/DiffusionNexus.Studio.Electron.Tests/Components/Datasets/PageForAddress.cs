using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Routing;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>
/// What the router does for the overview and for the dataset page: gives it the name out of the address, and renders it again when the address
/// changes. The query reaches the page by itself (SupplyParameterFromQuery).
/// </summary>
internal sealed class PageForAddress : ComponentBase, IDisposable
{
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    protected override void OnInitialized() => Navigation.LocationChanged += OnLocationChanged;

    public void Dispose() => Navigation.LocationChanged -= OnLocationChanged;

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => _ = InvokeAsync(StateHasChanged);

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var path = Navigation.ToBaseRelativePath(Navigation.Uri).Split('?')[0];
        if (path == "datasets")
        {
            builder.OpenComponent<DatasetsPage>(2);
            builder.CloseComponent();
            return;
        }

        if (!path.StartsWith("datasets/", StringComparison.Ordinal)) return;

        builder.OpenComponent<DatasetPage>(0);
        builder.AddAttribute(1, nameof(DatasetPage.Name), Uri.UnescapeDataString(path["datasets/".Length..]));
        builder.CloseComponent();
    }
}
