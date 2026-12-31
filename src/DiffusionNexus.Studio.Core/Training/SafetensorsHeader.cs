using System.Buffers.Binary;
using System.Text.Json;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>The beginning of a .safetensors file: how long it is, a list of what is in it, and what its maker noted.</summary>
internal static class SafetensorsHeader
{
    private const string Notes = "__metadata__";
    private const long Largest = 100_000_000;

    /// <summary>Whether the file ends where its header says that the last number ends.</summary>
    public static bool IsWhole(FileStream file) =>
        Read(file) is { } header && Ask(header.Json, false, root => file.Length == header.End + root.EnumerateObject().Where(p => p.Name != Notes).Max(p => p.Value.GetProperty("data_offsets")[1].GetInt64()));

    /// <summary>At which step AI-Toolkit saved it. Null: it does not say, or cannot be read right now.</summary>
    public static int? StepOf(string path)
    {
        try
        {
            using var file = AtomicFile.OpenRead(path);
            return Read(file) is { } header
                ? Ask<int?>(header.Json, null, root =>
                {
                    // A JSON text inside of the JSON: notes can only be texts.
                    using var info = JsonDocument.Parse(root.GetProperty(Notes).GetProperty("training_info").GetString() ?? "");
                    return info.RootElement.GetProperty("step").TryGetInt32(out var step) && step >= 0 ? step : null;
                })
                : null;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return null;
        }
    }

    private static (byte[] Json, long End)? Read(FileStream file)
    {
        var length = new byte[8];
        if (file.ReadAtLeast(length, 8, throwOnEndOfStream: false) < 8) return null;

        var header = BinaryPrimitives.ReadInt64LittleEndian(length);
        if (header is <= 0 or > Largest || header > file.Length - 8) return null;

        var json = new byte[header];
        return file.ReadAtLeast(json, json.Length, throwOnEndOfStream: false) == json.Length ? (json, 8 + header) : null;
    }

    private static T Ask<T>(byte[] json, T otherwise, Func<JsonElement, T> question)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return question(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException)
        {
            return otherwise;
        }
    }
}
