using DiffusionNexus.Studio.Electron.Services.Datasets;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Plays Windows: says what picture a video has, and can keep whoever asks waiting.</summary>
internal sealed class FakeVideoPictures : IVideoPictures
{
    private readonly List<string> _asked = [];
    private int _running;

    /// <summary>The names of the files it was asked for, in order.</summary>
    public IReadOnlyList<string> Asked { get { lock (_asked) return [.. _asked]; } }

    /// <summary>How many calls are waiting or working right now.</summary>
    public int Running => Volatile.Read(ref _running);

    /// <summary>Null: Windows has no picture.</summary>
    public (int Width, int Height)? Size { get; set; } = (480, 270);

    public SKColor Color { get; set; } = SKColors.Red;

    /// <summary>Set: every call waits for it.</summary>
    public ManualResetEventSlim? Hold { get; set; }

    /// <summary>How many of the next calls say that there is none, as Windows does while another program asks it too.</summary>
    public int Failures { get; set; }

    /// <summary>Set: runs before the answer, with the path.</summary>
    public Action<string>? Meanwhile { get; set; }

    public SKBitmap? Read(string path, int longSide)
    {
        lock (_asked) _asked.Add(Path.GetFileName(path));
        Interlocked.Increment(ref _running);
        try
        {
            Hold?.Wait(PatientWaits.Hold);
            Meanwhile?.Invoke(path);
            if (Size is not { } size || Failures-- > 0) return null;

            var bitmap = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            bitmap.Erase(Color);
            return bitmap;
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }
}
