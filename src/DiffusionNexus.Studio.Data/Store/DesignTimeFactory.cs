using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DiffusionNexus.Studio.Data.Store;

/// <summary>
/// Lets <c>dotnet ef migrations add</c> build the context. It points at a temp file, so the tools never
/// open Studio's real database.
/// </summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<StudioDbContext>
{
    public StudioDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<StudioDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "dn-studio-design-time.db")}")
            .Options);
}
