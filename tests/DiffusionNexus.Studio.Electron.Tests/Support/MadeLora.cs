using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>What AI-Toolkit saves of a training, made here: files that are whole and hold nothing.</summary>
internal static class MadeLora
{
    /// <param name="step">What AI-Toolkit writes into the file itself; null: nothing.</param>
    public static byte[] Bytes(int numbers = 32, byte fill = 1, int? step = null)
    {
        var notes = step is null ? "" : $$$"""  "__metadata__":{"training_info":"{\"step\": {{{step}}}}"}, """;
        var header = Encoding.UTF8.GetBytes($$$"""{{{{notes}}}"a":{"dtype":"U8","shape":[{{{numbers}}}],"data_offsets":[0,{{{numbers}}}]}}""");
        var bytes = new byte[8 + header.Length + numbers];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, header.Length);
        header.CopyTo(bytes, 8);
        bytes.AsSpan(8 + header.Length).Fill(fill);
        return bytes;
    }

    /// <summary>A saved step, five minutes old.</summary>
    public static string Save(string folder, string name, byte fill = 1, int? step = null)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".safetensors");
        File.WriteAllBytes(path, Bytes(fill: fill, step: step));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        return path;
    }

    /// <summary>A test picture of 8 × 12.</summary>
    public static string Sample(string folder, int step, int prompt, long made = 1000)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "samples")).FullName, $"{made}__{step:D9}_{prompt}.jpg");
        File.WriteAllBytes(path, DatasetFixture.Encode(8, 12, SKColors.Teal, SKEncodedImageFormat.Jpeg));
        return path;
    }
}
