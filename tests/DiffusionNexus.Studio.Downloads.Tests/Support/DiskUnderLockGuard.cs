using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace DiffusionNexus.Studio.Downloads.Tests.Support;

/// <summary>
/// Switched on for the whole test project: every queue that asks the disk, the network or the settings store while it holds
/// its lock throws, and the question is kept, so a test that swallowed the throw still fails in <see cref="AssertNone"/>.
/// </summary>
internal static class DiskUnderLockGuard
{
    public static ConcurrentQueue<string> Asked { get; } = new();

    [ModuleInitializer]
    internal static void SwitchOn() =>
        DownloadQueue.WhenDiskUnderLock = what =>
        {
            Asked.Enqueue(what);
            throw new InvalidOperationException($"The queue asked the disk while it held its lock: {what}.");
        };

    /// <summary>Called by the queue tests when they end: nothing asked the disk under the lock.</summary>
    public static void AssertNone()
    {
        if (!Asked.IsEmpty)
            throw new InvalidOperationException("The queue asked the disk while it held its lock: " + string.Join(", ", Asked.Distinct()));
    }
}
