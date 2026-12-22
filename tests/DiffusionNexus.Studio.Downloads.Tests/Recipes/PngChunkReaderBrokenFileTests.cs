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
    [InlineData("zTXt", 9_000_000)]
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
        byte[] stream = Compress(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 500))));
        stream.AsSpan(20, 40).Fill(0xFF);

        var chunks = await ReadAsync(RecipeTestFiles.PngOfChunks(
            RecipeTestFiles.Chunk("iTXt", [.. "prompt"u8, 0, 1, 0, 0, 0, .. stream]),
            RecipeTestFiles.Chunk("zTXt", [.. "workflow"u8, 0, 0, .. stream]),
            Text("parameters", "a cat")));

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
    }

    // It was read before compressed texts were inflated, and so was the recipe of such a picture (review round 1).
    [Theory]
    [InlineData("a cat\nSteps: 20")]
    [InlineData("(realistic:1.2), a cat\nSteps: 20")] // these two begin like a zlib stream (review round 2)
    [InlineData("80s photo, Kätzchen 猫\tand\r\nSteps: 20")]
    [InlineData("x")]
    [InlineData("x^")]
    [InlineData("")]
    public async Task APlainTextThatIsSaidToBeCompressed_IsReadAsItIs(string text)
    {
        var chunks = await ReadAsync(RecipeTestFiles.PngOfChunks(
            RecipeTestFiles.Chunk("iTXt", [.. "parameters"u8, 0, 1, 0, 0, 0, .. Encoding.UTF8.GetBytes(text)])));

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = text });
    }

    private static byte[] Flagged(string key, params byte[] body) => RecipeTestFiles.Chunk("iTXt", [.. Encoding.UTF8.GetBytes(key), 0, 1, 0, 0, 0, .. body]);

    // Zeros at the end, and letters in Latin-1. The last two begin like a zlib stream.
    [Theory]
    [InlineData("a cat\0", "a cat")]
    [InlineData("a cat\0\0\0", "a cat")]
    [InlineData("ein Kätzchen", "ein Kätzchen")]
    [InlineData("(realistic:1.2), fox\nSteps: 20\0", "(realistic:1.2), fox\nSteps: 20")]
    [InlineData("80s Kätze\nSteps: 20", "80s Kätze\nSteps: 20")]
    public async Task AFlaggedTextThatIsNotQuiteClean_IsReadAllTheSame(string latin1, string text)
    {
        var chunks = await ReadAsync(RecipeTestFiles.PngOfChunks(Flagged("parameters", Encoding.Latin1.GetBytes(latin1))));

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = text });
    }

    public enum Packing { Gzip, RawDeflate, ControlCharacters, ControlCharactersOfLatin1 }

    // The last round: a prompt of "KT(JMQH˯ .I-(", in the place of the good one before it.
    [Theory]
    [InlineData(Packing.Gzip)]
    [InlineData(Packing.RawDeflate)]
    [InlineData(Packing.ControlCharacters)]
    [InlineData(Packing.ControlCharactersOfLatin1)]
    public async Task WhatIsNeitherATextNorAStream_IsNoPrompt_AndReplacesNone(Packing packing)
    {
        var text = "a red fox\nSteps: 20, Sampler: Euler a, CFG scale: 7"u8;
        using var ms = new MemoryStream();
        if (packing == Packing.Gzip) using (var gzip = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(text);
        if (packing == Packing.RawDeflate) using (var raw = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) raw.Write(text);
        if (packing == Packing.ControlCharacters) ms.Write([.. "(realistic"u8, 1, .. "fox"u8]);
        if (packing == Packing.ControlCharactersOfLatin1) ms.Write([0x4B, 0x9C, 0x81, 0x41]);

        var alone = await ReadAsync(RecipeTestFiles.PngOfChunks(Flagged("parameters", ms.ToArray())));
        PngChunkReader.ReadTextChunks(Path.Combine(_dir, "x.png"), out var leftOut);
        var behindAGoodOne = await ReadAsync(RecipeTestFiles.PngOfChunks(Text("parameters", "a cat"), Flagged("parameters", ms.ToArray())));

        alone.Should().BeEmpty();
        leftOut.Should().BeTrue();
        behindAGoodOne.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
    }

    // Asked whether it is a text before it is inflated, no real stream may be taken for one: every level writes another beginning.
    [Fact]
    public void ARealStream_IsAlwaysInflated()
    {
        const string letters = "abcdefghij klmnop, (red:1.2) <lora:x:1>\n";
        var random = new Random(3);
        var path = Path.Combine(_dir, "real.png");
        for (var length = 0; length < 200; length++)
        {
            for (var level = 0; level <= 9; level++)
            {
                var text = string.Concat(Enumerable.Range(0, length).Select(_ => letters[random.Next(letters.Length)]));
                using var ms = new MemoryStream();
                using (var zlib = new ZLibStream(ms, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true)) zlib.Write(Encoding.UTF8.GetBytes(text));
                File.WriteAllBytes(path, RecipeTestFiles.PngOfChunks(Flagged("parameters", ms.ToArray())));

                PngChunkReader.ReadTextChunks(path)["parameters"].Should().Be(text, $"level {level}, {length} letters");
            }
        }
    }

    // ---------- the limits (review round 1: a picture under 1 MB took 5 GB of memory) ----------

    private const int Mb = 1024 * 1024;

    private static byte[] Compressed(string type, string key, byte[] text) =>
        RecipeTestFiles.Chunk(type, type == "zTXt" ? [.. Encoding.Latin1.GetBytes(key), 0, 0, .. Compress(text)] : [.. Encoding.Latin1.GetBytes(key), 0, 1, 0, 0, 0, .. Compress(text)]);

    private static byte[] Letters(int count)
    {
        var letters = new byte[count];
        Array.Fill(letters, (byte)'a');
        return letters;
    }

    /// <summary>What the reader took, and how much memory it asked for, all in all, to do so.</summary>
    private (Dictionary<string, string> Chunks, long Allocated) Measure(byte[] png)
    {
        var path = Path.Combine(_dir, "m.png");
        File.WriteAllBytes(path, png);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var chunks = PngChunkReader.ReadTextChunks(path);
        return (chunks, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Theory]
    [InlineData("zTXt", 9)]
    [InlineData("iTXt", 9)]
    [InlineData("zTXt", 200)]
    [InlineData("iTXt", 200)]
    public void ATextThatInflatesPastTheLimit_IsLeftOut_AndTheNextIsRead(string type, int megabytes)
    {
        var png = RecipeTestFiles.PngOfChunks(Compressed(type, "Comment", Letters(megabytes * Mb)), Text("parameters", "a cat"));
        png.Length.Should().BeLessThan(300_000);

        var (chunks, allocated) = Measure(png);

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
        allocated.Should().BeLessThan(40 * Mb);
    }

    [Theory]
    [InlineData("zTXt")]
    [InlineData("iTXt")]
    public void ATextOfTheLimit_IsReadWhole(string type)
    {
        var (chunks, _) = Measure(RecipeTestFiles.PngOfChunks(Compressed(type, "prompt", Letters(PngChunkReader.MaxTextBytes))));

        chunks["prompt"].Length.Should().Be(PngChunkReader.MaxTextBytes);
    }

    [Fact]
    public void AStoredTextPastTheLimit_IsNotEvenRead()
    {
        var (chunks, allocated) = Measure(RecipeTestFiles.PngOfChunks(
            RecipeTestFiles.Chunk("tEXt", [.. "Comment\0"u8, .. Letters(9 * Mb)]), Text("parameters", "a cat")));

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
        allocated.Should().BeLessThan(Mb);
    }

    [Fact]
    public void AllTextsTogether_EndTheReadingAtTheirLimit()
    {
        var (chunks, _) = Measure(RecipeTestFiles.PngOfChunks(
            [.. "abcde".Select(key => Compressed("zTXt", key.ToString(), Letters(7 * Mb))), Text("parameters", "a cat")]));

        chunks.Keys.Should().Equal(["a", "b", "c", "d"], "four times 7 MB, and nothing after the one that did not fit into 32");
    }

    [Fact]
    public void TextsThatAreInflatedInVain_CountToo()
    {
        var bomb = Compressed("zTXt", "Comment", Letters(20 * Mb));

        Measure(RecipeTestFiles.PngOfChunks([bomb, bomb, bomb, Text("parameters", "a cat")])).Chunks.Should().ContainKey("parameters");
        Measure(RecipeTestFiles.PngOfChunks([bomb, bomb, bomb, bomb, bomb, Text("parameters", "a cat")])).Chunks.Should().BeEmpty();
    }

    [Theory]
    [InlineData(1023, true)]
    [InlineData(1024, false)]
    public void After1024Texts_NoneIsRead(int before, bool isRead)
    {
        var (chunks, _) = Measure(RecipeTestFiles.PngOfChunks([.. Enumerable.Range(0, before).Select(i => Text($"k{i}", "x")), Text("parameters", "a cat")]));

        chunks.ContainsKey("parameters").Should().Be(isRead);
        chunks.Should().HaveCount(1024);
    }

    // Review round 2: a stream of empty blocks takes seconds for its size alone.
    [Theory]
    [InlineData("zTXt")]
    [InlineData("iTXt")]
    public void ACompressedTextOfMoreThan2Megabytes_IsNotInflated(string type)
    {
        var noise = new byte[3 * Mb];
        new Random(1).NextBytes(noise);

        var (chunks, _) = Measure(RecipeTestFiles.PngOfChunks(Compressed(type, "Comment", noise), Text("parameters", "a cat")));

        chunks.Should().Equal(new Dictionary<string, string> { ["parameters"] = "a cat" });
    }

    // What is read counts as well as what it inflates to: each of these is 7 MB as it stands.
    [Fact]
    public void TextsAsTheyStand_CountTowardsTheLimitOfAFile()
    {
        var (chunks, _) = Measure(RecipeTestFiles.PngOfChunks(
            [.. "abcde".Select(key => RecipeTestFiles.Chunk("tEXt", [(byte)key, 0, .. Letters(7 * Mb)])), Text("parameters", "a cat")]));

        chunks.Keys.Should().Equal("a", "b", "c", "d");
    }

    // Review round 2: with nothing said about it the answer was "no generation data", and it was kept.
    [Theory]
    [InlineData("tEXt", "prompt", 9 * Mb, true)]
    [InlineData("zTXt", "prompt", 9 * Mb, true)]
    [InlineData("iTXt", "parameters", 9 * Mb, true)]
    [InlineData("tEXt", "workflow", 9 * Mb, false)]
    [InlineData("zTXt", "promptly", 9 * Mb, false)]
    [InlineData("tEXt", "prompt", 9, false)]
    public void ATextTheReadersUse_ThatWasTooLong_IsTold(string type, string key, int length, bool isTold)
    {
        var path = Path.Combine(_dir, "told.png");
        File.WriteAllBytes(path, RecipeTestFiles.PngOfChunks(type == "tEXt"
            ? RecipeTestFiles.Chunk(type, [.. Encoding.Latin1.GetBytes(key), 0, .. Letters(length)])
            : Compressed(type, key, Letters(length))));

        PngChunkReader.ReadTextChunks(path, out var leftOut);

        leftOut.Should().Be(isTold);
    }

    [Fact]
    public void ATextTheReadersUse_BehindTheMostTexts_IsToldToo()
    {
        var path = Path.Combine(_dir, "behind.png");
        File.WriteAllBytes(path, RecipeTestFiles.PngOfChunks([.. Enumerable.Range(0, 1100).Select(i => Text($"k{i}", "x")), Text("prompt", "{}")]));

        PngChunkReader.ReadTextChunks(path, out var leftOut).Should().HaveCount(1024);

        leftOut.Should().BeTrue();
    }

    // ---------- many chunks (review round 2: 200,000 took 6 s, because the file's length was asked for with each) ----------

    [Fact]
    public async Task APngOfManyChunks_IsReadAtOnce()
    {
        byte[] empty = [0, 0, 0, 0, .. "IDAT"u8, 0, 0, 0, 0];
        var many = new byte[200_000 * empty.Length];
        for (var at = 0; at < many.Length; at += empty.Length) empty.CopyTo(many, at);
        var path = Path.Combine(_dir, "many.png");
        File.WriteAllBytes(path, RecipeTestFiles.PngOfChunks(many, Text("parameters", "a cat\nSteps: 20")));

        // Both walks: without a settings text the EXIF chunk is looked for as well.
        var read = Task.Factory.StartNew(() => GenerationDataReader.Read(path), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        (await read.WaitAsync(TimeSpan.FromSeconds(3))).Data.Steps.Should().Be(20);
        File.WriteAllBytes(path, RecipeTestFiles.PngOfChunks(many));
        read = Task.Factory.StartNew(() => GenerationDataReader.Read(path), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        (await read.WaitAsync(TimeSpan.FromSeconds(3))).State.Should().Be(GenerationReadState.NoData);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public void AfterTheMostChunksOfAnyKind_TheLookForTheExifChunkEnds(int most, bool isFound)
    {
        var path = Path.Combine(_dir, "exif.png");
        var other = RecipeTestFiles.Chunk("IDAT", [1, 2, 3]);
        File.WriteAllBytes(path, RecipeTestFiles.PngOfChunks(other, other, other, RecipeTestFiles.Chunk("eXIf", [1, 2, 3])));

        (RecipeFileReader.ReadPngExifChunk(path, most) is not null).Should().Be(isFound);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public void AfterTheMostChunksOfAnyKind_TheReadingEnds(int most, bool isRead)
    {
        var path = Path.Combine(_dir, "most.png");
        var other = RecipeTestFiles.Chunk("IDAT", [1, 2, 3]);
        File.WriteAllBytes(path, RecipeTestFiles.PngOfChunks(Text("Software", "Studio"), other, other, Text("parameters", "a cat")));

        var chunks = PngChunkReader.ReadTextChunks(path, out _, most);

        chunks.Should().ContainKey("Software", "what was read before counts");
        chunks.ContainsKey("parameters").Should().Be(isRead);
    }

    private static byte[] Compress(byte[] text)
    {
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(text);
        return ms.ToArray();
    }

    /// <summary>keyword, 0, compression flag, method 0, language tag, 0, translated keyword, 0, text.</summary>
    private static byte[] InternationalText(string key, string value, bool compressed)
    {
        var text = Encoding.UTF8.GetBytes(value);
        if (compressed) text = Compress(text);
        return RecipeTestFiles.Chunk("iTXt",
            [.. Encoding.UTF8.GetBytes(key), 0, (byte)(compressed ? 1 : 0), 0, .. "de"u8, 0, .. "Schlüssel"u8, 0, .. text]);
    }
}
