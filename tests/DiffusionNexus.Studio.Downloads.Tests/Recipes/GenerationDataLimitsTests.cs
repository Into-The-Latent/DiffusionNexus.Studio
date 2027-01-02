using System.Text;
using DiffusionNexus.Studio.Core.Tests.Logging;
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

    // Ends a test that hangs, and no other: with all projects side by side, what takes 2 s alone took more than 10 (#178).
    private static readonly TimeSpan Guard = TimeSpan.FromMinutes(2);

    /// <summary>On a thread of its own with a time limit, so a text that keeps the readers busy fails and does not hang the run.</summary>
    private static Task<GenerationRead> ReadAsync(params (string Key, string Value)[] texts) =>
        Task.Factory.StartNew(() => GenerationDataReader.FromTexts(new RecipeFileText(RecipeFileFormat.Png, texts.ToDictionary(t => t.Key, t => t.Value))),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(Guard);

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

    // Loader nodes with rows, or one node for each LoRA.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThousandsOfLorasAgainstALongListOfHashes_AreNotLookedUp(bool inRows)
    {
        string Loras(int count) => "{" + string.Join(",", Enumerable.Range(0, count).Chunk(inRows ? 200 : 1).Select((some, node) => $"\"{node}\":" + (inRows
            ? "{\"class_type\":\"Power Lora Loader (rgthree)\",\"inputs\":{"
                + string.Join(",", some.Select(i => $"\"l{i}\":{{\"on\":true,\"lora\":\"n{i}.safetensors\",\"strength\":1}}")) + "}}"
            : $"{{\"class_type\":\"LoraLoader\",\"inputs\":{{\"lora_name\":\"n{some[0]}.safetensors\",\"strength_model\":1}}}}"))) + "}";
        var settings = "a cat\nSteps: 20, Lora hashes: \"" + Repeat("b: c, ", 60_000) + "\"";

        var many = await ReadAsync(("prompt", Loras(900)), ("parameters", settings));
        many.Data.Steps.Should().Be(20, "the text is read all the same");
        many.Data.Loras.Should().BeEmpty();
        many.Data.ReadError.Should().NotBeNullOrEmpty();

        (await ReadAsync(("prompt", Loras(50)), ("parameters", settings))).Data.Loras.Should().HaveCount(50);
    }

    // ---------- the shapes of review round 2 ----------

    private static string Node(string inputs, string own = "") => $$$"""{"1":{"class_type":"KSampler","inputs":{"seed":7,"sampler_name":"euler"{{{inputs}}}}{{{own}}}}}""";

    private static string Literals(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $",\"w{i}\":0"));

    [Fact]
    public async Task ANodeOfTooManyProperties_IsNotRead()
    {
        // class_type, inputs, seed and sampler_name are four of them.
        (await ReadAsync(("prompt", Node(Literals(508))))).Data.Seed.Should().Be(7);
        ShouldBeLeftOut(await ReadAsync(("prompt", Node(Literals(509)))));
        (await ReadAsync(("prompt", Node("", Literals(508))))).Data.Seed.Should().Be(7);
        ShouldBeLeftOut(await ReadAsync(("prompt", Node("", Literals(509)))));
        ShouldBeLeftOut(await ReadAsync(("prompt", Node(Literals(300), Literals(300)))));
    }

    [Fact]
    public async Task ANodeWithALongId_IsNotRead_NorOneThatNamesIt()
    {
        string id = new('q', GenerationDataReader.MaxIdLength), more = id + "q";
        const string Other = "{\"class_type\":\"X\",\"inputs\":{}}";
        string Graph(string node, string target) => $$$"""{"1":{"class_type":"KSampler","inputs":{"seed":7,"sampler_name":"euler","model":["{{{target}}}",0]}},"{{{node}}}":{{{Other}}}}""";

        (await ReadAsync(("prompt", Graph(id, id)), ("parameters", "a cat\nSteps: 20"))).Data.Seed.Should().Be(7);
        (await ReadAsync(("prompt", Graph(more, "2")), ("parameters", "a cat\nSteps: 20"))).Data.ReadError.Should().NotBeNull();
        (await ReadAsync(("prompt", Graph("2", more)), ("parameters", "a cat\nSteps: 20"))).Data.ReadError.Should().NotBeNull();
    }

    /// <summary>Not through the limits: the tracer itself is quick about it (59,000 rows took half a minute). Counted in work, not in time: eight times the rows are about eight times the work, and were 64 times.</summary>
    [Fact]
    public void ALoaderOfManyRows_IsTracedAtOnce_WithTheSameAnswer()
    {
        Trace(5_000, out _);
        var few = Trace(5_000, out _);
        var many = Trace(40_000, out var traced);

        (many / few).Should().BeLessThan(30);
        traced.Loras.Should().HaveCount(40_000);
        (traced.Loras[7].Name, traced.Loras[7].StrengthModel).Should().Be(("n7", 0.5));

        static long Trace(int rows, out ImageGenerationData traced)
        {
            var graph = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(
                """{"1":{"class_type":"KSampler","inputs":{"model":["2",0]}},"2":{"class_type":"Lora Loader Stack (rgthree)","inputs":{"x":0"""
                + string.Concat(Enumerable.Range(0, rows).Select(i => $",\"lora_{i}\":\"n{i}.safetensors\",\"strength_{i}\":0.5")) + "}}}")!;
            ImageGenerationData? answer = null;
            var work = ThreadWork.Of(() => answer = ComfyUiPromptTracer.Trace(graph, null, 0, 0));
            traced = answer!;
            return work;
        }
    }

    /// <summary>Whose hash is whose, with everything the old lookup did: the first entry counts, the list comes before the JSON, case says nothing.</summary>
    [Fact]
    public async Task TheHashes_AreFoundAsBefore()
    {
        var settings = "a <lora:one:1> <lora:TWO:1> <lora:three:1> <lora:four:1>\nSteps: 20, "
            + "Lora hashes: \"one: , ONE: 11, one: 12, two:22\", Hashes: {\"lora:two\": \"no\", \"LORA:Three\": 5, \"lora:three\": \"33\", \"lora:three\": \"34\"}";

        (await ReadAsync(("parameters", settings))).Data.Loras.Select(l => (l.Name, l.Hash)).Should().Equal(("one", "11"), ("TWO", "22"), ("three", "33"), ("four", null));
    }

    // A name that is half a character stops the look at the list, for whoever has to go past it: as before, the data then cannot be read.
    [Fact]
    public async Task ABrokenNameInTheHashes_StopsTheLook_ForTheOnesBehindIt()
    {
        const string hashes = "Hashes: {\"lora:one\": \"11\", \"\\ud800\": \"22\", \"lora:two\": \"33\"}";

        (await ReadAsync(("parameters", $"a <lora:one:1>\nSteps: 20, {hashes}"))).Data.Loras.Should().ContainSingle().Which.Hash.Should().Be("11");
        ShouldBeLeftOut(await ReadAsync(("parameters", $"a <lora:two:1>\nSteps: 20, {hashes}")));
    }

    // Two rows of one name: the last counts, in each place it is named.
    [Fact]
    public void TwoRowsOfOneName_AreTheLastOne()
    {
        var graph = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>("""
            {"1":{"class_type":"KSampler","inputs":{"model":["2",0]}},
             "2":{"class_type":"Lora Loader Stack (rgthree)","inputs":{"lora_01":"first.safetensors","strength_01":0.1,"lora_01":"last.safetensors","strength_01":0.9}}}
            """)!;

        ComfyUiPromptTracer.Trace(graph, null, 0, 0).Loras.Select(l => (l.Name, l.StrengthModel)).Should().Equal(("last", 0.9), ("last", 0.9));
    }

    [Fact]
    public async Task LongNamesAgainstManyHashes_TakeNoTime()
    {
        string Name(int i) => i.ToString("0000", System.Globalization.CultureInfo.InvariantCulture) + new string('n', 19_000);
        var graph = "{\"1\":{\"class_type\":\"Power Lora Loader (rgthree)\",\"inputs\":{"
            + string.Join(",", Enumerable.Range(0, 50).Select(i => $"\"l{i}\":{{\"on\":true,\"lora\":\"{Name(i)}\",\"strength\":1}}")) + "}}}";
        var settings = "a\nSteps: 20, Hashes: {" + Repeat("\"\":\"\",", 63_000 / 6 * 6) + "\"a\":\"\"}";
        var before = GC.GetTotalAllocatedBytes();

        var read = await ReadAsync(("prompt", graph), ("parameters", settings));

        read.Data.Loras.Should().HaveCount(50);
        (GC.GetTotalAllocatedBytes() - before).Should().BeLessThan(200_000_000, "it was 21 GB");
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
            await Task.Run(() => { while (Volatile.Read(ref reads) == 0) Thread.Sleep(1); }).WaitAsync(Guard);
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
            await reading.WaitAsync(Guard);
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
