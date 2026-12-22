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

        // Nothing right now: the pages that are left keep no data of their own (the Gallery's went with #74).
        return services;
    }
}
