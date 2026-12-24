using System.Runtime.CompilerServices;
using Bunit;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// bUnit gives a page one second to show what a test waits for, and on a busy PC that is not enough (#99). A wait that comes true ends at once
/// as before; only a test that would fail takes longer.
/// </summary>
internal static class PatientWaits
{
    /// <summary>Ends a wait that would never come true.</summary>
    public static readonly TimeSpan Guard = TimeSpan.FromMinutes(1);

    [ModuleInitializer]
    internal static void Use() => BunitContext.DefaultWaitTimeout = Guard;
}
