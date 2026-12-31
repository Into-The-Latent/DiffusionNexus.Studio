using System.Diagnostics;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery.Tagging;

/// <summary>ONNX Runtime itself (#82), on a model of 226 bytes; and, when it is asked for, on the real one.</summary>
public sealed class OnnxPictureTaggerTests(ITestOutputHelper output) : IDisposable
{
    // Takes a square of 8 × 8 and answers with four numbers from 0 to 1: how blue, how red, how green and how bright it is. Made with the Python
    // package onnx: ReduceMean over height and width, then MatMul with a 3 × 4 matrix whose rows are blue, green, red.
    private const string Colours =
        "CAg61wEKOQoFaW5wdXQSBG1lYW4iClJlZHVjZU1lYW4qDQoEYXhlc0ABQAKgAQcqDwoIa2VlcGRpbXMYAKABAgoZCgRtZWFuCgFtEgZvdXRwdXQiBk1hdE11bBIHY29sb3Vycyo7"
        + "CAMIBBABQgFtSjCBgIA7AAAAAAAAAAABVqs6AAAAAAAAAACBgIA7AVarOgAAAACBgIA7AAAAAAFWqzpaHwoFaW5wdXQSFgoUCAESEAoCCAEKAggICgIICAoCCANiGAoGb3V0cHV0"
        + "Eg4KDAgBEggKAggBCgIIBEIECgAQDQ==";

    private const string Words = "tag_id,name,category,count\n1,general,9,0\n2,explicit,9,0\n3,green,0,0\n4,bright,0,0\n";

    private readonly GalleryFixture _fixture = new();
    private readonly OnnxPictureTagger _tagger = new();

    public void Dispose()
    {
        _tagger.Dispose();
        _fixture.Dispose();
    }

    private string Save(string name, string text)
    {
        var path = Path.Combine(_fixture.Root, name);
        File.WriteAllText(path, text);
        return path;
    }

    private string Model()
    {
        var path = Path.Combine(_fixture.Root, "model.onnx");
        File.WriteAllBytes(path, Convert.FromBase64String(Colours));
        return path;
    }

    private Task<ITaggerUse> UseAsync() => _tagger.UseAsync(Model(), Save("words.csv", Words), 1, CancellationToken.None);

    private string Picture(string name, SKColor color)
    {
        var path = Path.Combine(_fixture.Root, name);
        File.WriteAllBytes(path, DatasetFixture.Encode(40, 40, color, SKEncodedImageFormat.Png));
        return path;
    }

    [Fact]
    public async Task APicture_GetsItsRatingAndTags_ByItsColoursInTheModelsOrder()
    {
        await using var use = await UseAsync();

        var red = await use.TagAsync(Picture("red.png", SKColors.Red), CancellationToken.None);
        var blue = await use.TagAsync(Picture("blue.png", SKColors.Blue), CancellationToken.None);
        var white = await use.TagAsync(Picture("white.png", SKColors.White), CancellationToken.None);

        (red.RatingLabel, blue.RatingLabel).Should().Be(("explicit", "general"));
        red.RatingScore.Should().BeApproximately(1, 0.001);
        red.Tags.Should().BeEmpty("one colour of three is a third, under the threshold");
        white.Tags.Select(t => t.Name).Should().BeEquivalentTo("green", "bright");
    }

    [Fact]
    public async Task AFileThatIsNoPicture_CostsOnlyItself()
    {
        await using var use = await UseAsync();

        await ((Func<Task>)(() => use.TagAsync(Save("a.png", "words"), CancellationToken.None))).Should().ThrowAsync<InvalidDataException>();

        (await use.TagAsync(Picture("blue.png", SKColors.Blue), CancellationToken.None)).RatingLabel.Should().Be("general");
    }

    // The Gallery and a dataset's check at the same time (#141): one gigabyte, not two.
    [Fact]
    public async Task TwoWhoUseIt_ShareOneModel_UntilTheLastHasEnded()
    {
        var blue = Picture("blue.png", SKColors.Blue);
        var first = await UseAsync();
        var second = await UseAsync();
        _tagger.Opened.Should().Be(1);

        await first.DisposeAsync();
        await first.DisposeAsync();
        (await second.TagAsync(blue, CancellationToken.None)).RatingLabel.Should().Be("general");
        await ((Func<Task>)(() => first.TagAsync(blue, CancellationToken.None))).Should().ThrowAsync<ObjectDisposedException>();
        _tagger.IsLoaded.Should().BeTrue();

        await second.DisposeAsync();
        _tagger.IsLoaded.Should().BeFalse();

        await using var third = await UseAsync();
        (await third.TagAsync(blue, CancellationToken.None)).RatingLabel.Should().Be("general");
        _tagger.Opened.Should().Be(2);
    }

    [Fact]
    public async Task TheScores_AreThoseOfTheGeneralWords()
    {
        await using var use = await UseAsync();

        var white = await use.ScoreAsync(Picture("white.png", SKColors.White), CancellationToken.None);
        var red = await use.ScoreAsync(Picture("red.png", SKColors.Red), CancellationToken.None);

        use.Words.Should().Equal("green", "bright");
        white.Select(s => (double)s).Should().HaveCount(2).And.OnlyContain(s => s > 0.99);
        ((double)red[0], (double)red[1]).Should().Match<(double Green, double Bright)>(s => s.Green < 0.01 && s.Bright > 0.3 && s.Bright < 0.35);
    }

    // Otherwise every single picture of the gallery would be the one to find it out.
    [Fact]
    public async Task AModelAndAListThatDoNotBelongTogether_AreRefusedWhenTheyAreLoaded()
    {
        var load = () => _tagger.UseAsync(Model(), Save("words.csv", Words + "5,dog,0,0\n"), 1, CancellationToken.None);

        await load.Should().ThrowAsync<InvalidDataException>().WithMessage("*4 words*5*");
        _tagger.IsLoaded.Should().BeFalse();
    }

    [Fact]
    public async Task AFileThatIsNoModel_IsRefused_AndHoldsNothing()
    {
        var model = Save("model.onnx", "words");

        await ((Func<Task>)(() => _tagger.UseAsync(model, Save("words.csv", Words), 1, CancellationToken.None))).Should().ThrowAsync<Exception>();

        File.Delete(model);
        File.Exists(model).Should().BeFalse();
    }

    [Fact]
    public async Task ACallThatWasStopped_LoadsNothing()
    {
        var load = () => _tagger.UseAsync(Model(), Save("words.csv", Words), 1, new CancellationToken(canceled: true));

        await load.Should().ThrowAsync<OperationCanceledException>();
    }

    // The package's privacy note: telemetry is on by default in Microsoft's builds, and an event may be out before it can be switched off by a call.
    // ONNX Runtime does not say whether it is off; what can be seen is that the variable is there before its first call.
    [Fact]
    public void TheTelemetrysVariable_IsSetBeforeTheEnvironmentIsMade()
    {
        Environment.SetEnvironmentVariable(TaggerRuntime.NoTelemetry, null);
        string? seen = null;

        var runtime = TaggerRuntime.Begin(() =>
        {
            seen = Environment.GetEnvironmentVariable("ORT_DISABLE_TELEMETRY");
            return Microsoft.ML.OnnxRuntime.OrtEnv.Instance();
        });

        seen.Should().Be("1");
        runtime.Version.Should().Be(typeof(Microsoft.ML.OnnxRuntime.OrtEnv).Assembly.GetName().Version!.ToString(3), "the DLL is the package's, not one of Windows");
    }

    // The number of threads can be read back. The setting cannot: what is held is that it is among those the session is given.
    [Fact]
    public void TheOptions_HaveTheThreads_AndNoSpinningIsAmongTheSettingsThatArePassed()
    {
        using var options = TaggerRuntime.Options(3);

        options.IntraOpNumThreads.Should().Be(3);
        TaggerRuntime.Settings.Should().Contain("session.intra_op.allow_spinning", "0");
    }

    /// <summary>
    /// The real model, once, when the variable <c>STUDIO_TESTS_TAGGER</c> names a folder that holds its two files. Writes down how long a picture takes.
    /// </summary>
    [RealTaggerFact]
    public async Task TheRealModel_SaysTheFourRatings_AndTheSameOfOnePictureTwice()
    {
        var folder = Environment.GetEnvironmentVariable(RealTaggerFactAttribute.Variable)!;
        var words = Path.Combine(folder, "selected_tags.csv");
        using (var reader = new StreamReader(words)) TaggerWords.Read(reader).Ratings.Should().Equal("general", "sensitive", "questionable", "explicit");

        var threads = Math.Max(1, Environment.ProcessorCount / 2);
        var watch = Stopwatch.StartNew();
        await using var use = await _tagger.UseAsync(Path.Combine(folder, "model.onnx"), words, threads, CancellationToken.None);
        output.WriteLine($"Loaded in {watch.ElapsedMilliseconds} ms, {threads} threads of {Environment.ProcessorCount}.");

        var said = new List<PictureTags>();
        foreach (var color in new[] { SKColors.Red, SKColors.Blue, SKColors.Red })
        {
            said.Add(await use.TagAsync(Picture($"{said.Count}.png", color), CancellationToken.None));
            output.WriteLine($"{color}: {said[^1].RatingLabel} {said[^1].RatingScore:0.000}; {string.Join(", ", said[^1].Tags.Select(t => $"{t.Name} {t.Confidence:0.00}"))}");
        }

        said[2].Should().BeEquivalentTo(said[0], o => o.WithStrictOrdering());
        said[0].Tags.Should().Contain(t => t.Name.StartsWith("red_"), "red and blue are not swapped");
        said[1].Tags.Should().Contain(t => t.Name.StartsWith("blue_"));

        const int Many = 40;
        var random = new Random(82);
        var paths = Enumerable.Range(0, Many).Select(i => Noise($"n{i}.png", 1024, 1536, random)).ToArray();
        watch.Restart();
        foreach (var path in paths) await use.TagAsync(path, CancellationToken.None);
        var all = watch.Elapsed;
        var numbers = new float[448 * 448 * 3];
        watch.Restart();
        foreach (var path in paths) TaggerPicture.Read(path, 448, numbers);
        output.WriteLine($"{Many} pictures of 1024 x 1536: {all.TotalMilliseconds / Many:0} ms each, {watch.Elapsed.TotalMilliseconds / Many:0} ms of it reading and decoding.");

        output.WriteLine($"ONNX Runtime {TaggerRuntime.Instance.Version}.");
    }

    private string Noise(string name, int width, int height, Random random)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor((uint)random.Next() | 0xFF000000));
            using var paint = new SKPaint { IsAntialias = true };
            for (var i = 0; i < 300; i++)
            {
                paint.Color = new SKColor((uint)random.Next() | 0xFF000000);
                canvas.DrawCircle(random.Next(width), random.Next(height), random.Next(10, 200), paint);
            }
        }

        var path = Path.Combine(_fixture.Root, name);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private sealed class RealTaggerFactAttribute : FactAttribute
    {
        public const string Variable = "STUDIO_TESTS_TAGGER";

        public RealTaggerFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
                Skip = $"Needs the real model: set {Variable} to a folder with model.onnx and selected_tags.csv.";
        }
    }
}
