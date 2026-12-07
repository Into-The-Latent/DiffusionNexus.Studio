namespace DiffusionNexus.Studio.Electron.Mockups;

/// <summary>
/// MOCKUP (slice 2). What a mock button says instead of doing anything: "Mockup: this would …",
/// shown for a few seconds. One per mock page; the page renders it with MockNote and hands it to
/// its parts. No mock button stays silent, so a mockup is never mistaken for a working feature.
/// </summary>
public sealed class MockNotes
{
    private int _generation;

    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The note on screen, or null.</summary>
    public string? Text { get; private set; }

    /// <summary>Raised when a note appears or goes; the hide comes from a timer, off the render thread.</summary>
    public event Action? Changed;

    /// <param name="action">What the button would do, lower case: "upscale small images".</param>
    public void Show(string action)
    {
        var generation = Interlocked.Increment(ref _generation);
        Text = $"Mockup: this would {action}";
        Changed?.Invoke();
        _ = HideLaterAsync(generation);
    }

    private async Task HideLaterAsync(int generation)
    {
        await Task.Delay(Duration).ConfigureAwait(false);

        // A newer note keeps its own full time.
        if (Volatile.Read(ref _generation) != generation) return;

        Text = null;
        Changed?.Invoke();
    }
}
