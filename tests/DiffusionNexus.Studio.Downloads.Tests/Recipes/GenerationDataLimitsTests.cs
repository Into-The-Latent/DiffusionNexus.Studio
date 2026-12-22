using System.Text;
using DiffusionNexus.Studio.Downloads.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>
/// Review round 1 of #78: a gallery holds any file, so none may keep a thread or the memory busy, and Studio never stands in the way of
/// the program that writes one.
/// </summary>
public sealed class GenerationDataLimitsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dn-generation-limits").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private static string Repeat(string text, int length) => string.Concat(Enumerable.Repeat(text, length / text.Length + 1))[..length];

    /// <summary>On a thread of its own with a time limit, so a text that keeps the readers busy fails and does not hang the run.</summary>
    private static Task<GenerationRead> ReadAsync(params (string Key, string Value)[] texts) =>
        Task.Factory.StartNew(() => GenerationDataReader.FromTexts(new RecipeFileText(RecipeFileFormat.Png, texts.ToDictionary(t => t.Key, t => t.Value))),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10));

    private static void ShouldBeLeftOut(GenerationRead read)
    {
        (read.State, read.IsFileFault).Should().Be((GenerationReadState.NotReadable, false));
        read.Error.Should().NotBeNullOrWhiteSpace();
        read.Data.Prompt.Should().BeNull();
    }

    // ---------- the settings text ----------

    [Theory]
    [InlineData("<lora:a")]
    [InlineData(", ")]
    [InlineData("a: b, ")]
    public async Task ASettingsTextOfTheLimit_IsRead_AndOneMoreIsNot(string worst)
    {
        const string start = "a cat\nSteps: 20, Other: ";
        var text = start + Repeat(worst, GenerationDataReader.MaxSettingsLength - start.Length);

        var read = await ReadAsync(("parameters", text));
        (read.State, read.Data.Steps).Should().Be((GenerationReadState.Read, 20));

        ShouldBeLeftOut(await ReadAsync(("parameters", text + "x")));
    }

    // ---------- the workflow ----------

    /// <summary>Two samplers and savers that each take the next one's picture: from every saver the tracer walks on to the end.</summary>
    private static string Chain(int nodes, int linksEach = 0)
    {
        var graph = new StringBuilder("""{"0":{"class_type":"KSampler","inputs":{"sampler_name":"euler"}},"1":{"class_type":"KSampler","inputs":{}}""");
        for (var i = 2; i < nodes; i++)
        {
            graph.Append($$""","{{i}}":{"class_type":"SaveImage","inputs":{"images":["{{i + 1}}",0]""");
            for (var k = 0; k < linksEach; k++) graph.Append($$""","{{k}}":["{{2 + (i + k * 7) % (nodes - 2)}}",0]""");
            graph.Append("}}");
        }

        return graph.Append('}').ToString();
    }

    [Fact]
    public async Task AWorkflowOfTheMostNodes_IsRead_AndOneMoreIsNot()
    {
        var read = await ReadAsync(("prompt", Chain(GenerationDataReader.MaxGraphNodes)));
        (read.State, read.Data.Sampler).Should().Be((GenerationReadState.Read, "euler"));

        ShouldBeLeftOut(await ReadAsync(("prompt", Chain(GenerationDataReader.MaxGraphNodes + 1))));
    }

    [Fact]
    public async Task AWorkflowOfTheMostCharacters_IsRead_AndOneMoreIsNot()
    {
        string Graph(int length)
        {
            const string start = """{"1":{"class_type":"KSampler","inputs":{"seed":7,"sampler_name":"euler","positive":["2",0]}},"2":{"class_type":"CLIPTextEncode","inputs":{"text":" """, end = "\"}}}";
            return start + new string('a', length - start.Length - end.Length) + end;
        }

        (await ReadAsync(("prompt", Graph(GenerationDataReader.MaxGraphLength)))).Data.Seed.Should().Be(7);
        ShouldBeLeftOut(await ReadAsync(("prompt", Graph(GenerationDataReader.MaxGraphLength + 1))));
    }

    // Few nodes and many links between them take as long as many nodes.
    [Theory]
    [InlineData(300, 20, true)]
    [InlineData(300, 200, false)]
    [InlineData(1000, 5, false)]
    public async Task AWorkflowThatWouldBeWalkedForMinutes_IsNotRead(int nodes, int linksEach, bool isRead)
    {
        var read = await ReadAsync(("prompt", Chain(nodes, linksEach)));

        if (isRead) read.Data.Sampler.Should().Be("euler");
        else ShouldBeLeftOut(read);
    }

    // For each LoRA of the workflow the text's hashes are gone through.
    [Fact]
    public async Task ThousandsOfLorasAgainstALongListOfHashes_AreNotLookedUp()
    {
        string Loras(int count) => """{"1":{"class_type":"Power Lora Loader (rgthree)","inputs":{""" + string.Join(",", Enumerable.Range(0, count)
            .Select(i => $$"""{{'"'}}l{{i}}":{"on":true,"lora":"n{{i}}.safetensors","strength":1}""")) + "}}}";
        var settings = "a cat\nSteps: 20, Lora hashes: \"" + Repeat("b: c, ", 60_000) + "\"";

        var many = await ReadAsync(("prompt", Loras(10_000)), ("parameters", settings));
        many.Data.Steps.Should().Be(20, "the text is read all the same");
        many.Data.Loras.Should().BeEmpty();
        many.Data.ReadError.Should().NotBeNullOrEmpty();

        (await ReadAsync(("prompt", Loras(50)), ("parameters", settings))).Data.Loras.Should().HaveCount(50);
    }

    [Fact]
    public async Task ATextThatIsLeftOut_TakesNothingFromTheOther()
    {
        const string graph = """{"1":{"class_type":"KSampler","inputs":{"seed":7,"sampler_name":"euler"}}}""";

        var read = await ReadAsync(("prompt", graph), ("parameters", "a cat\nSteps: 20, " + new string('x', GenerationDataReader.MaxSettingsLength)));

        (read.State, read.Error, read.Data.Seed, read.Data.Steps).Should().Be((GenerationReadState.Read, null, 7, null));
    }

    // ---------- the EXIF block ----------

    private static byte[] CommentJpeg => RecipeTestFiles.JpegWithUserComment(false, "UNICODE\0"u8.ToArray(), Encoding.BigEndianUnicode.GetBytes("a cat\nSteps: 20"));

    [Fact]
    public void OfABigJpeg_OnlyTheStartIsRead()
    {
        var path = Path.Combine(_dir, "big.jpg");
        using (var file = File.Create(path))
        {
            file.Write(CommentJpeg.AsSpan(..^2));
            file.SetLength(60_000_000);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var read = GenerationDataReader.Read(path);

        read.Data.Steps.Should().Be(20);
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(JpegExifReader.MostBytes + 1_000_000);
    }

    [Theory]
    [InlineData(63, GenerationReadState.Read)]
    [InlineData(65, GenerationReadState.NoData)]
    public void ACommentFarBehindTheStart_IsNoData_AndNoError(int segmentsBefore, GenerationReadState state)
    {
        // Each segment before it is 64 KB: 63 of them are under the 4 MB that are read, 65 are not.
        byte[] segment = [0xFF, 0xE0, 0xFF, 0xFF, .. new byte[0xFFFF - 2]];
        var path = Path.Combine(_dir, "far.jpg");
        File.WriteAllBytes(path, [0xFF, 0xD8, .. Enumerable.Repeat(segment, segmentsBefore).SelectMany(s => s), .. CommentJpeg[2..]]);

        var read = GenerationDataReader.Read(path);

        (read.State, read.Error).Should().Be((state, null));
    }

    [Fact]
    public void AnExifChunkPastTheLimit_IsNotRead()
    {
        var path = Path.Combine(_dir, "x.png");
        var tiff = RecipeTestFiles.TiffWithUserComment(false, "UNICODE\0"u8.ToArray(), Encoding.BigEndianUnicode.GetBytes("a cat\nSteps: 20"));
        File.WriteAllBytes(path, RecipeTestFiles.PngWithExif([.. tiff, .. new byte[1000]]));
        GenerationDataReader.Read(path).Data.Steps.Should().Be(20);

        File.WriteAllBytes(path, RecipeTestFiles.PngWithExif([.. tiff, .. new byte[JpegExifReader.MostBytes]]));
        GenerationDataReader.Read(path).State.Should().Be(GenerationReadState.NoData);
    }

    // ---------- the file belongs to others ----------

    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    public async Task WhileAFileIsRead_ItCanBeWritten_Renamed_AndDeleted(string kind)
    {
        var bytes = kind == "jpg" ? CommentJpeg : RecipeTestFiles.PngWithText(("parameters", "a cat\nSteps: 20"));
        var (path, other) = (Path.Combine(_dir, "held." + kind), Path.Combine(_dir, "renamed." + kind));
        File.WriteAllBytes(path, bytes);
        var isDone = false;
        var reads = 0;

        // One read after the other, so nearly every step below meets one.
        var reading = Task.Factory.StartNew(() =>
        {
            while (!Volatile.Read(ref isDone))
            {
                GenerationDataReader.Read(path);
                Interlocked.Increment(ref reads);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            await Task.Run(() => { while (Volatile.Read(ref reads) == 0) Thread.Sleep(1); }).WaitAsync(TimeSpan.FromSeconds(10));
            var step = () =>
            {
                for (var i = 0; i < 100; i++)
                {
                    using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) file.Write(bytes);
                    File.Move(path, other);
                    File.Move(other, path);
                    File.Delete(path);
                    File.WriteAllBytes(path, bytes);
                }
            };

            step.Should().NotThrow();
        }
        finally
        {
            Volatile.Write(ref isDone, true);
            await reading.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    public void AFileThatAnotherProgramHoldsForWriting_IsRead(string kind)
    {
        var path = Path.Combine(_dir, "written." + kind);
        File.WriteAllBytes(path, kind == "jpg" ? CommentJpeg : RecipeTestFiles.PngWithText(("parameters", "a cat\nSteps: 20")));

        using var writer = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

        GenerationDataReader.Read(path).Data.Steps.Should().Be(20);
    }
}
