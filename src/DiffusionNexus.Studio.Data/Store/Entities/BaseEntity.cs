namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>An entity with the audit fields <see cref="StudioDbContext.SaveChangesAsync(CancellationToken)"/> fills in.</summary>
internal abstract class BaseEntity
{
    public int Id { get; set; }

    /// <summary>
    /// When the row was first created. Left at default, the context fills it in on save; the import
    /// sets the old app's value instead, which the context then keeps.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the row was last changed; set by the context on every save of a changed row.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }
}
