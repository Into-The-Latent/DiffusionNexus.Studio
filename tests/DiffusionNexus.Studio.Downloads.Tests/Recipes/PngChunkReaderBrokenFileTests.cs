using System.IO.Compression;
using System.Text;
using DiffusionNexus.Studio.Downloads.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>
/// #78: the Gallery reads any PNG, not only Civitai's, so a chunk length that cannot be true must end the reading, and a
/// compressed iTXt chunk is text like the others.
/// </summary>
public sealed class PngChunkReaderBrokenFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dn-png-chunks").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    /// <summary>On a thread of its own with a time limit: a reader that loops for ever fails the test and does not hang the run.</summary>
    private async Task<Dictionary<string, string>> ReadAsync(byte[] png)
    {
        var path = Path.Combine(_dir, "x.png");
        await File.WriteAllBytesAsync(path, png);
        return await Task.Factory.StartNew(() => PngChunkReader.ReadTextChunks(path), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static byte[] Text(string key, string value) =>
        RecipeTestFiles.Chunk("tEXt", [.. Encoding.Latin1.GetBytes(key), 0, .. Encoding.Latin1.GetBytes(value)]);

    [Theory]
    [InlineData("tEXt", 0xFFFFFFF4)] // -12: back to this chunk's own start, for ever
    [InlineData("IDAT", 0xFFFFFFF4)]
    [InlineData("tEXt", 0x80000000)]
    [InlineData("tEXt", 0x7FFFFFFF)] // more than an array can hold
    [InlineData("IDAT", 0x7FFFFFFF)]
    [InlineData("tEXt", 1000)]
    public async Task ALengthThatCannotBeTrue_EndsTheReading_AndKeepsWhatWasRead(string type, uint saidLength)
    {
        var chunks = await ReadAsync(RecipeTestFiles.PngOfChunks(
            Text("parameters", "a cat"),
            RecipeTestFiles.Chunk(type, "prompt\0{}"u8.ToArray(), saidLength),
            Text("later", "never reached")));

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
    }

    [Fact]
    public async Task ATextChunkThatEndsWithTheFile_IsRead()
    {
        // The length is true to the last byte: only the CRC and the IEND are missing.
        var png = RecipeTestFiles.PngOfChunks(Text("parameters", "a cat"));

        var chunks = await ReadAsync(png[..^16]);

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
    }

    [Fact]
    public async Task InternationalText_IsRead_CompressedOrPlain()
    {
        var chunks = await ReadAsync(RecipeTestFiles.PngOfChunks(
            InternationalText("parameters", "ein Kätzchen 猫", compressed: true),
            InternationalText("prompt", "ein Füchschen 狐", compressed: false)));

        chunks.Should().Equal(new Dictionary<string, string>
        {
            ["parameters"] = "ein Kätzchen 猫",
            ["prompt"] = "ein Füchschen 狐",
        });
    }

    [Fact]
    public async Task ACorruptCompressedText_IsSkipped_AndTheRestIsRead()
    {
        var chunks = await ReadAsync(RecipeTestFiles.PngOfChunks(
            RecipeTestFiles.Chunk("iTXt", [.. "prompt"u8, 0, 1, 0, 0, 0, .. "no zlib stream"u8]),
            Text("parameters", "a cat")));

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
    }

    /// <summary>keyword, 0, compression flag, method 0, language tag, 0, translated keyword, 0, text.</summary>
    private static byte[] InternationalText(string key, string value, bool compressed)
    {
        var text = Encoding.UTF8.GetBytes(value);
        if (compressed)
        {
            using var ms = new MemoryStream();
            using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(text);
            text = ms.ToArray();
        }
        return RecipeTestFiles.Chunk("iTXt",
            [.. Encoding.UTF8.GetBytes(key), 0, (byte)(compressed ? 1 : 0), 0, .. "de"u8, 0, .. "Schlüssel"u8, 0, .. text]);
    }
}
