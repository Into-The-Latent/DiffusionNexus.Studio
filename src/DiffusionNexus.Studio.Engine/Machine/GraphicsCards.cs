using System.Globalization;
using System.Runtime.InteropServices;
using DiffusionNexus.Installer.SDK.Services;

namespace DiffusionNexus.Studio.Engine.Machine;

internal interface IGraphicsCards
{
    /// <summary>Asks for the cards of this PC. Never throws for what it finds.</summary>
    Task<CardAnswer> LookAsync(CancellationToken ct);
}

/// <summary>Asks NVIDIA's own tool, and Windows when that does not answer.</summary>
internal sealed class GraphicsCards(IProcessRunner programs, Func<IReadOnlyList<DisplayAdapter>>? adapters = null) : IGraphicsCards
{
    private const string FromNvidia = @"PCI\VEN_10DE";
    private readonly Func<IReadOnlyList<DisplayAdapter>> _adapters = adapters ?? DisplayAdapters.Read;

    public async Task<CardAnswer> LookAsync(CancellationToken ct)
    {
        var answer = await NvidiaSmi.AskAsync(programs, "--query-gpu=index,name,memory.total,driver_version,compute_cap --format=csv,noheader,nounits", ct).ConfigureAwait(false);
        var cards = answer.Select(Parse).OfType<GraphicsCard>().ToList();
        if (cards.Count > 0) return new CardAnswer(cards, [], DriverMissing: false);

        var known = _adapters();
        return new CardAnswer(
            [],
            [.. known.Where(a => !IsNvidia(a)).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase)],
            known.Any(IsNvidia));

        static bool IsNvidia(DisplayAdapter adapter) => adapter.Id.StartsWith(FromNvidia, StringComparison.OrdinalIgnoreCase);
    }

    // "0, NVIDIA GeForce RTX 5090, 32607, 591.44, 12.0". A name may hold a comma: the others are counted from their end.
    private static GraphicsCard? Parse(string line)
    {
        var parts = line.Split(',', StringSplitOptions.TrimEntries);
        return parts.Length >= 5
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && long.TryParse(parts[^3], NumberStyles.None, CultureInfo.InvariantCulture, out var mebibytes)
            && Version.TryParse(parts[^1], out var compute)
            ? new GraphicsCard(index, string.Join(", ", parts[1..^3]), mebibytes << 20, parts[^2], compute)
            : null;
    }
}

/// <summary><c>nvidia-smi</c>, which comes with NVIDIA's driver.</summary>
internal static class NvidiaSmi
{
    /// <summary>Its lines; none when it is not there, does not answer in ten seconds or says that something is wrong.</summary>
    public static async Task<IReadOnlyList<string>> AskAsync(IProcessRunner programs, string arguments, CancellationToken ct)
    {
        // Where the driver puts it; a PC whose PATH was cut has it there too.
        var installed = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        try
        {
            var answer = await programs.RunAsync(new ProcessRunOptions
            {
                FileName = File.Exists(installed) ? installed : "nvidia-smi", Arguments = arguments, Timeout = TimeSpan.FromSeconds(10)
            }, ct).ConfigureAwait(false);
            return answer.IsSuccess ? answer.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return [];
        }
    }
}

/// <summary>A graphics card as Windows knows it, with or without a driver.</summary>
/// <param name="Id">Begins with <c>PCI\VEN_</c> and the maker's number.</param>
internal sealed record DisplayAdapter(string Name, string Id);

internal static unsafe partial class DisplayAdapters
{
    /// <summary>The cards in this PC's slots, each one as often as it has outputs.</summary>
    public static IReadOnlyList<DisplayAdapter> Read()
    {
        List<DisplayAdapter> adapters = [];
        for (uint i = 0; ; i++)
        {
            var device = new Device { Size = (uint)sizeof(Device) };
            if (!EnumDisplayDevices(null, i, ref device, 0)) return adapters;

            var adapter = new DisplayAdapter(new string(device.Description), new string(device.Id));

            // A remote desktop or a virtual screen is no card.
            if (adapter.Id.StartsWith("PCI", StringComparison.OrdinalIgnoreCase)) adapters.Add(adapter);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Device
    {
        public uint Size;
        public fixed char Name[32];
        public fixed char Description[128];
        public uint Flags;
        public fixed char Id[128];
        public fixed char Key[128];
    }

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevices(string? device, uint number, ref Device answer, uint flags);
}
