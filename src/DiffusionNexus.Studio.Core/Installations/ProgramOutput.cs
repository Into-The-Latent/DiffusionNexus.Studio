using System.Text;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Core.Installations;

/// <summary>What a program writes: where its page is, and how it is shown (#166).</summary>
public static partial class ProgramOutput
{
    // What the programs say right before their own address. Any other address may be of something they ask.
    private static readonly string[] Marks = ["see the GUI go to", "Running on local URL", "running on"];

    /// <summary>The address of its page, on this PC only; null: it has not said yet.</summary>
    public static string? AddressIn(string output, InstallationKind kind)
    {
        // Its start command has the port in it, and it says so only when all is built.
        if (kind == InstallationKind.AiToolkit) return AiToolkitClient.Address;

        string? any = null;
        foreach (var line in Clean(output).Split('\n'))
        {
            if (Address().Match(line) is not { Success: true } found || !int.TryParse(found.Groups["port"].Value, out var port) || port is < 1 or > 65535) continue;

            var address = $"{found.Groups["scheme"].Value.ToLowerInvariant()}://{(found.Groups["host"].Value is "0.0.0.0" ? "127.0.0.1" : found.Groups["host"].Value.ToLowerInvariant())}:{port}";
            if (Marks.Any(m => line.Contains(m, StringComparison.OrdinalIgnoreCase))) return address;

            any ??= address;
        }

        return kind is InstallationKind.Other or InstallationKind.SwarmUi or InstallationKind.InvokeAi ? any : null;
    }

    /// <summary>It has said where its page is, at whatever address.</summary>
    public static bool SaysItIsThere(string output) => Clean(output).Split('\n').Any(l => AnyAddress().Match(l) is { Success: true } found && Marks.Any(m => l[..found.Index].Contains(m, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Without a terminal's codes, and of a line that was written over again and again its last state. Lines end with \n.</summary>
    public static string Clean(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var clean = new StringBuilder(output.Length);
        foreach (var line in Codes().Replace(output, "").Replace("\r\n", "\n").Split('\n'))
        {
            var last = line.Split('\r', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
            foreach (var c in last)
            {
                if (c == '\t' || !char.IsControl(c)) clean.Append(c);
            }

            clean.Append('\n');
        }

        return clean.ToString(0, clean.Length - 1);
    }

    [GeneratedRegex(@"(?<scheme>https?)://(?<host>localhost|127\.0\.0\.1|0\.0\.0\.0):(?<port>\d{1,5})(?![\w.@:-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    [GeneratedRegex(@"https?://[^\s/]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnyAddress();

    // Colours and the like; a window's title; the rest of two letters.
    [GeneratedRegex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)?|[@-Z\\^_])", RegexOptions.CultureInvariant)]
    private static partial Regex Codes();
}
