using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Engine.Machine;

namespace DiffusionNexus.Studio.Engine
{
    /// <summary>A program that holds memory of the graphics card.</summary>
    public sealed record MemoryUser(string Program, long Bytes);

    /// <summary>The card's memory now.</summary>
    /// <param name="Programs">The ones that hold the most, the largest first. Windows' numbers: together they can be more than the card has.</param>
    public sealed record CardMemory(long FreeBytes, IReadOnlyList<MemoryUser> Programs)
    {
        /// <summary>What Studio's own engine holds already; not among the programs, which the user could close.</summary>
        public long EngineBytes { get; init; }
    }
}

namespace DiffusionNexus.Studio.Engine.Machine
{
    internal interface IGraphicsMemory
    {
        /// <summary>Null: nobody knows.</summary>
        Task<CardMemory?> LookAsync(GraphicsCard card, CancellationToken ct);
    }

    /// <summary>
    /// What is free, from <c>nvidia-smi</c>; who holds the rest, from Windows' counters: on Windows nvidia-smi does not say how much a program holds
    /// ("[N/A]").
    /// </summary>
    internal sealed class GraphicsMemory(
        IProcessRunner programs, Func<IReadOnlyList<(int ProcessId, long Bytes)>?>? counters = null, Func<int, string?>? nameOf = null, Func<int, bool>? isEngine = null)
        : IGraphicsMemory
    {
        // Every window holds a little. Only what is worth closing is named.
        private const long WorthNaming = 200L << 20;

        private readonly Func<IReadOnlyList<(int ProcessId, long Bytes)>?> _counters = counters ?? GpuCounters.Read;
        private readonly Func<int, string?> _nameOf = nameOf ?? NameOf;
        private readonly Func<int, bool> _isEngine = isEngine ?? (_ => false);

        public async Task<CardMemory?> LookAsync(GraphicsCard card, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(card);

            var id = card.Index.ToString(CultureInfo.InvariantCulture);
            var answer = await NvidiaSmi.AskAsync(programs, $"--id={id} --query-gpu=memory.free --format=csv,noheader,nounits", ct).ConfigureAwait(false);
            if (answer.Count == 0 || !long.TryParse(answer[0], NumberStyles.None, CultureInfo.InvariantCulture, out var mebibytes)) return null;

            var all = _counters() ?? [];

            // A browser is many processes and one program.
            var users = all
                .Where(c => !_isEngine(c.ProcessId))
                .Select(c => (Name: _nameOf(c.ProcessId), c.Bytes))
                .Where(c => c.Name is not null)
                .GroupBy(c => c.Name!, StringComparer.OrdinalIgnoreCase)
                .Select(g => new MemoryUser(g.Key, g.Sum(c => c.Bytes)))
                .Where(u => u.Bytes >= WorthNaming)
                .OrderByDescending(u => u.Bytes);
            return new CardMemory(mebibytes << 20, [.. users]) { EngineBytes = all.Where(c => _isEngine(c.ProcessId)).Sum(c => c.Bytes) };
        }

        /// <summary>Null: it has ended since.</summary>
        internal static string? NameOf(int processId)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                return process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                return null;
            }
        }
    }

    /// <summary>Windows' counters "GPU Process Memory", the ones the Task Manager shows. By their English names: a German Windows has others for the user.</summary>
    internal static unsafe partial class GpuCounters
    {
        private const string Path = @"\GPU Process Memory(*)\Dedicated Usage";
        private const uint Large = 0x400, MoreData = 0x800007D2;

        /// <summary>Per process and card; null when this Windows has no such counters.</summary>
        public static IReadOnlyList<(int ProcessId, long Bytes)>? Read()
        {
            if (PdhOpenQuery(null, 0, out var query) != 0) return null;

            try
            {
                if (PdhAddEnglishCounter(query, Path, 0, out var counter) != 0 || PdhCollectQueryData(query) != 0) return null;

                uint size = 0, count = 0;
                if (PdhGetFormattedCounterArray(counter, Large, ref size, ref count, null) != MoreData) return null;

                var buffer = new byte[size];
                fixed (byte* items = buffer)
                {
                    if (PdhGetFormattedCounterArray(counter, Large, ref size, ref count, items) != 0) return null;

                    List<(int, long)> found = [];
                    foreach (var item in new ReadOnlySpan<Item>(items, (int)count))
                    {
                        // Its status: 0 and 1 are good values.
                        if (item.Status <= 1 && item.Value > 0 && ProcessOf(new string(item.Name)) is { } id) found.Add((id, item.Value));
                    }

                    return found;
                }
            }
            finally
            {
                _ = PdhCloseQuery(query);
            }
        }

        /// <summary>"pid_1234_luid_0x…_phys_0" is of the process 1234.</summary>
        internal static int? ProcessOf(string instance)
        {
            var parts = instance.Split('_');
            return parts is ["pid", var number, ..] && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Item
        {
            public char* Name;
            public uint Status;
            public long Value;
        }

        [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint PdhOpenQuery(string? source, nuint userData, out nint query);

        [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint PdhAddEnglishCounter(nint query, string path, nuint userData, out nint counter);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhCollectQueryData(nint query);

        [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
        private static partial uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, ref uint count, byte* items);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhCloseQuery(nint query);
    }
}
