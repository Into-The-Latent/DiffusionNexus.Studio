using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>
/// The picture Explorer shows for a video (#93). Windows makes it, with the codecs that are installed on the PC: nothing is shipped, and no
/// licence question arises.
/// </summary>
/// <remarks>
/// <see cref="IThumbnailCache"/> and not the simpler <c>IShellItemImageFactory</c>, because it can be told to keep nothing: Windows keeps the
/// pictures of a network folder in a <c>Thumbs.db</c> in that very folder, and Studio writes nothing into the folders it shows. The preview
/// is kept in Studio's own cache anyway. Windows' own decoders run in a process of their own, so a broken video does not end Studio.
/// <para>It shows, takes and changes nothing of the user's, so it does not ask for a window of Studio's first, as the clipboard has to.</para>
/// </remarks>
internal sealed class WindowsVideoPictures(ILogger? logger = null) : IVideoPictures
{
    private const int ExtractDoNotCache = 0x20;

    private readonly ILogger _log = logger ?? NullLogger.Instance;

    private static readonly Guid ShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid LocalThumbnailCache = new("50ef4544-ac9f-4a8e-b21b-8a26180db13f");

    /// <inheritdoc />
    /// <remarks>Never on a window's thread: Windows says itself that it may take long.</remarks>
    public SKBitmap? Read(string path, int longSide) => OperatingSystem.IsWindows() ? ReadOnWindows(path, longSide) : null;

    [SupportedOSPlatform("windows")]
    private SKBitmap? ReadOnWindows(string path, int longSide)
    {
        if (SHCreateItemFromParsingName(path, 0, ShellItem, out var item) is not 0 and var why) return None(path, why);

        object? cache = null;
        ISharedBitmap? shared = null;
        try
        {
            cache = Activator.CreateInstance(Type.GetTypeFromCLSID(LocalThumbnailCache, throwOnError: true)!)!;

            // A file without a picture is refused here. Its icon, which Explorer shows then, is never given.
            var answer = ((IThumbnailCache)cache).GetThumbnail(item, (uint)longSide, ExtractDoNotCache, out shared, out _, 0);
            if (answer != 0 || shared is null) return None(path, answer);
            return shared.GetSharedBitmap(out var bitmap) == 0 && shared.GetSize(out var size) == 0 ? Copy(bitmap, size) : null;
        }
        finally
        {
            Marshal.Release(item);
            if (shared is not null) Marshal.ReleaseComObject(shared);
            if (cache is not null) Marshal.ReleaseComObject(cache);
        }
    }

    private SKBitmap? None(string path, int why)
    {
        _log.Debug($"Windows gave no picture of a video (0x{why:X8}).", path);
        return null;
    }

    /// <summary>The pixels, top row first. The bitmap stays Windows'.</summary>
    [SupportedOSPlatform("windows")]
    private static SKBitmap? Copy(nint bitmap, Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return null;

        // A video has no transparent parts, and what Windows leaves in the fourth byte means nothing.
        var copy = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = size.Width, Height = -size.Height, Planes = 1, BitsPerPixel = 32 };
        var screen = GetDC(0);
        try
        {
            if (GetDIBits(screen, bitmap, 0, (uint)size.Height, copy.GetPixels(), ref header, 0) == size.Height) return copy;
        }
        finally
        {
            _ = ReleaseDC(0, screen);
        }

        copy.Dispose();
        return null;
    }

    [ComImport, Guid("f676c15d-596a-4ce2-8234-33996f445db1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IThumbnailCache
    {
        [PreserveSig]
        int GetThumbnail(
            nint item, uint side, int flags, [MarshalAs(UnmanagedType.Interface)] out ISharedBitmap? bitmap, out int foundFlags, nint thumbnailId);
    }

    // Only its first methods, in their order.
    [ComImport, Guid("091162a4-bc96-411f-aae8-c5122cd03363"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISharedBitmap
    {
        [PreserveSig]
        int GetSharedBitmap(out nint bitmap);

        [PreserveSig]
        int GetSize(out Size size);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int Width;
        public int Height;
    }

    /// <summary><c>BITMAPINFOHEADER</c>. A negative height: the top row comes first.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitsPerPixel;
        public int Compression;
        public int ImageSize;
        public int PixelsPerMeterX;
        public int PixelsPerMeterY;
        public int ColorsUsed;
        public int ColorsImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, in Guid type, out nint item);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int GetDIBits(nint context, nint bitmap, uint firstRow, uint rows, nint pixels, ref BitmapHeader header, uint usage);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseDC(nint window, nint context);
}
