using DiffusionNexus.Studio.Electron.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Electron.Mockups;

public static class MockupServiceCollectionExtensions
{
    /// <summary>
    /// Everything the mockup pages need. One call from Program.cs, so taking the mockups out later is
    /// deleting this call and the two Mockups folders.
    /// </summary>
    public static IServiceCollection AddStudioMockups(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<MockDatasetStore>();
        services.AddSingleton<MockGalleryStore>();
        services.AddSingleton<ISearchSource, MockDatasetSearchSource>();

        return services;
    }
}
