using System.Runtime.InteropServices;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>Whether a mouse button is held down right now, as Windows knows it (#81). Only reads.</summary>
internal static class MouseButtons
{
    private const int Left = 0x01, Right = 0x02;

    /// <summary>
    /// The left or the right one: Windows names them by where they are, and the user may have swapped them. Of this very moment, whatever
    /// window or program the mouse is over.
    /// </summary>
    public static bool IsOneDown() => OperatingSystem.IsWindows() && (IsDown(Left) || IsDown(Right));

    // The highest bit is the state now; the lowest says that it was pressed since somebody asked last, and counts for nothing.
    private static bool IsDown(int button) => (GetAsyncKeyState(button) & 0x8000) != 0;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int key);
}
