using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>
/// Puts files on Windows' clipboard the way Explorer's Ctrl+C does (#79), which Electron's clipboard cannot: <c>CF_HDROP</c>, the list of
/// their paths, and "Preferred DropEffect" = copy, so that pasting them in Explorer copies and never moves.
/// </summary>
/// <remarks>
/// <b>No test and no script calls <see cref="SetAsync"/>:</b> the clipboard is the user's. The bytes are made by functions of their own,
/// and those are tested.
/// </remarks>
internal static class WindowsFileClipboard
{
    /// <summary>The size of <c>DROPFILES</c>, and with it where the paths begin.</summary>
    private const int HeaderSize = 20;

    // Another program may have the clipboard open; as a rule for a few milliseconds.
    private const int Attempts = 10;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// The block of <c>CF_HDROP</c>: a <c>DROPFILES</c> (the offset of the paths; a point and a flag, which only a drop has; 1 for UTF-16),
    /// then each path with a zero behind it, and one more zero behind the last. Little-endian, as everything in Windows.
    /// </summary>
    /// <param name="paths">Full paths. They are written as Windows spells them, with backslashes.</param>
    internal static byte[] DropFiles(IReadOnlyList<string> paths)
    {
        var text = new StringBuilder();
        foreach (var path in paths) text.Append(Path.GetFullPath(path)).Append('\0');
        text.Append('\0');

        var block = new byte[HeaderSize + text.Length * sizeof(char)];
        BinaryPrimitives.WriteUInt32LittleEndian(block, HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(16), 1);
        MemoryMarshal.AsBytes(text.ToString().AsSpan()).CopyTo(block.AsSpan(HeaderSize));
        return block;
    }

    /// <summary>What the target is to do with the files: <c>DROPEFFECT_COPY</c>.</summary>
    internal static byte[] CopyEffect() => [1, 0, 0, 0];

    /// <summary>False: the files are not on the clipboard. When nobody let go of it, it still holds what it held before.</summary>
    [SupportedOSPlatform("windows")]
    public static async Task<bool> SetAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return false;

        var files = DropFiles(paths);
        for (var attempt = 1; ; attempt++)
        {
            // Each try is one call from the first to the last step: the window, and the clipboard it opened, belong to the thread.
            if (await Task.Run(() => TrySet(files)) is { } isSet) return isSet;
            if (attempt == Attempts) return false;

            await Task.Delay(RetryDelay);
        }
    }

    /// <returns>Null: another program has the clipboard open.</returns>
    [SupportedOSPlatform("windows")]
    private static bool? TrySet(byte[] files)
    {
        // Whoever fills the clipboard has to have a window, or Windows refuses the data. This one is only for messages: nobody sees it.
        var window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, HwndMessage, 0, 0, 0);
        if (window == 0) return false;

        try
        {
            if (!OpenClipboard(window)) return null;

            // From here on CloseClipboard has to come, whatever happens: a clipboard that stays open is closed to every other program.
            nint list = 0, effect = 0;
            try
            {
                // Before the clipboard is emptied: without memory it keeps what it holds.
                list = GlobalOf(files);
                effect = GlobalOf(CopyEffect());
                if (list == 0 || !EmptyClipboard()) return false;

                // What Windows took is Windows' to free. Without the effect pasting copies too: that is what Explorer does by itself.
                if (effect != 0 && RegisterClipboardFormat("Preferred DropEffect") is var format and not 0 && SetClipboardData(format, effect) != 0) effect = 0;
                if (SetClipboardData(CfHdrop, list) == 0)
                {
                    EmptyClipboard();
                    return false;
                }

                list = 0;
                return true;
            }
            finally
            {
                CloseClipboard();
                if (list != 0) GlobalFree(list);
                if (effect != 0) GlobalFree(effect);
            }
        }
        finally
        {
            // At once: Windows sends the owner a message when the next program copies something, and nobody would answer here. The data
            // stays, because it is there already and not made when somebody asks for it.
            DestroyWindow(window);
        }
    }

    /// <summary>The bytes in memory the clipboard can take; 0 when there is none.</summary>
    [SupportedOSPlatform("windows")]
    private static nint GlobalOf(byte[] bytes)
    {
        var memory = GlobalAlloc(GmemMoveable, (nuint)bytes.Length);
        if (memory == 0) return 0;

        var at = GlobalLock(memory);
        if (at == 0)
        {
            GlobalFree(memory);
            return 0;
        }

        Marshal.Copy(bytes, 0, at, bytes.Length);
        GlobalUnlock(memory);
        return memory;
    }

    private const uint CfHdrop = 15;
    private const uint GmemMoveable = 2;
    private const nint HwndMessage = -3;

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowEx(
        uint exStyle, string className, string? windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint owner);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetClipboardData(uint format, nint memory);

    [DllImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GlobalAlloc(uint flags, nuint bytes);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GlobalLock(nint memory);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint memory);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GlobalFree(nint memory);
}
