using DiffusionNexus.Studio.Data.Store;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A library database whose state the test sets; nothing is opened.</summary>
internal sealed class FakeStudioDatabase : IStudioDatabase
{
    public DatabaseStatus Status { get; set; } = DatabaseStatus.Ready;

    public string? Error { get; set; }

    public Task InitializeAsync(CancellationToken ct = default) => Task.CompletedTask;
}
