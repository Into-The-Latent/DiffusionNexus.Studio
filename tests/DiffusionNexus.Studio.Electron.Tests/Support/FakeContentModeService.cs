using DiffusionNexus.Studio.Core.Content;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>An in-memory content mode: the test sets it directly or through the service methods, which raise Changed.</summary>
internal sealed class FakeContentModeService : IContentModeService
{
    public ContentMode Mode { get; set; } = ContentMode.Sfw;

    public StartMode StartMode { get; set; } = StartMode.AsLeft;

    public int Loads { get; private set; }

    public event Action? Changed;

    /// <summary>How many handlers listen: a component that was disposed must have let go.</summary>
    public int Listeners => Changed?.GetInvocationList().Length ?? 0;

    public Task LoadAsync(CancellationToken ct = default)
    {
        Loads++;
        return Task.CompletedTask;
    }

    public Task SetModeAsync(ContentMode mode, CancellationToken ct = default)
    {
        Mode = mode;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task SetStartModeAsync(StartMode start, CancellationToken ct = default)
    {
        StartMode = start;
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
