using System.Text;
using System.Text.Json;
using DiffusionNexus.Studio.Downloads.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>#78: the public door into the readers says what came of the reading and never throws for a file.</summary>
public sealed class GenerationDataReaderTests : IDisposable
{
    private const string Graph = """
        {"1":{"class_type":"CheckpointLoaderSimple","inputs":{"ckpt_name":"sdxl.safetensors"}},
         "2":{"class_type":"LoraLoader","inputs":{"model":["1",0],"clip":["1",1],"lora_name":"style\\ink.safetensors","strength_model":0.8,"strength_clip":0.8}},
         "3":{"class_type":"CLIPTextEncode","inputs":{"text":"a red fox","clip":["2",1]}},
         "4":{"class_type":"CLIPTextEncode","inputs":{"text":"blurry","clip":["2",1]}},
         "5":{"class_type":"FluxGuidance","inputs":{"conditioning":["3",0],"guidance":3.5}},
         "6":{"class_type":"KSampler","inputs":{"seed":42,"steps":25,"cfg":6.5,"sampler_name":"euler","scheduler":"karras","denoise":0.55,
              "model":["2",0],"positive":["5",0],"negative":["4",0],"latent_image":["9",0]}}}
        """;

    private const string SettingsText = """
        a cat <lora:foo:0.7>, studio
        Negative prompt: blurry
        Steps: 20, Sampler: Euler a, Schedule type: Karras, CFG scale: 7, Distilled CFG Scale: 2.5, Seed: 5, Size: 512x768, Model: dream, Denoising strength: 0.4
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("dn-generation-data").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private GenerationRead ReadPng(params (string Key, string Value)[] texts) =>
        GenerationDataReader.Read(Write("x.png", RecipeTestFiles.PngWithText(texts)));

    [Fact]
    public void AComfyUiPng_GivesTheGraphsValues()
    {
        var read = ReadPng(("prompt", Graph));

        read.State.Should().Be(GenerationReadState.Read);
        read.Error.Should().BeNull();
        read.Denoise.Should().Be(0.55);
        read.Data.Should().BeEquivalentTo(new ImageRecipeData
        {
            Format = RecipeFileFormat.Png,
            Source = RecipeDataSource.ComfyUiWorkflow,
            SourceNote = "Read from the original image file (ComfyUI workflow embedded)",
            Prompt = "a red fox",
            NegativePrompt = "blurry",
            Checkpoint = "sdxl.safetensors",
            Sampler = "euler",
            Scheduler = "karras",
            Steps = 25,
            Cfg = 6.5,
            Guidance = 3.5,
            Seed = 42,
            Loras = [new RecipeLoraUse("ink", @"style\ink.safetensors", 0.8, null)],
        });
    }

    [Fact]
    public void AnA1111Png_GivesTheTextsValues()
    {
        var read = ReadPng(("parameters", SettingsText));

        read.State.Should().Be(GenerationReadState.Read);
        read.Error.Should().BeNull();
        ShouldBeTheSettingsText(read, RecipeFileFormat.Png);
    }

    [Fact]
    public void AJpegWithAUserComment_GivesTheTextsValues()
    {
        var read = GenerationDataReader.Read(Write("x.jpg", RecipeTestFiles.JpegWithUserComment(false, "UNICODE\0"u8.ToArray(),
            Encoding.BigEndianUnicode.GetBytes(SettingsText))));

        read.State.Should().Be(GenerationReadState.Read);
        read.Error.Should().BeNull();
        ShouldBeTheSettingsText(read, RecipeFileFormat.Jpeg);
    }

    private static void ShouldBeTheSettingsText(GenerationRead read, RecipeFileFormat format)
    {
        read.Denoise.Should().Be(0.4);
        read.Data.Should().BeEquivalentTo(new ImageRecipeData
        {
            Format = format,
            Source = RecipeDataSource.SettingsText,
            SourceNote = "Read from the original image file (settings text)",
            Prompt = "a cat, studio",
            NegativePrompt = "blurry",
            Checkpoint = "dream",
            Sampler = "Euler a",
            Scheduler = "Karras",
            Steps = 20,
            Cfg = 7,
            Guidance = 2.5,
            Seed = 5,
            Loras = [new RecipeLoraUse("foo", null, 0.7, null)],
        });
    }

    [Fact]
    public void Denoise_TheGraphWins_TheTextFillsItsGap()
    {
        var withoutDenoise = Graph.Replace("\"denoise\":0.55,", "");

        ReadPng(("prompt", Graph), ("parameters", SettingsText)).Denoise.Should().Be(0.55);
        ReadPng(("prompt", withoutDenoise), ("parameters", SettingsText)).Denoise.Should().Be(0.4);
        ReadPng(("prompt", withoutDenoise)).Denoise.Should().BeNull("a value that was not read is unknown, never 1");
    }

    /// <summary>The recipe's data is saved in recipe.json, whose layout the old app shares: it knows no denoise.</summary>
    [Fact]
    public void TheRecipesData_IsTheSame_AndHoldsNoDenoise()
    {
        var path = Write("x.png", RecipeTestFiles.PngWithText(("prompt", Graph), ("parameters", SettingsText)));

        var recipe = JsonSerializer.Serialize(ImageRecipeReader.Read(path));

        recipe.Should().Be(JsonSerializer.Serialize(GenerationDataReader.Read(path).Data));
        recipe.Should().NotContainEquivalentOf("denois");
    }

    [Fact]
    public void APictureWithoutGenerationData_IsNoData()
    {
        ShouldBeEmpty(ReadPng(), GenerationReadState.NoData);
        ShouldBeEmpty(ReadPng(("Software", "Paint")), GenerationReadState.NoData);
        ShouldBeEmpty(GenerationDataReader.Read(Write("x.jpg", [0xFF, 0xD8, 0xFF, 0xD9])), GenerationReadState.NoData);
    }

    // Phones and cameras write their own words there.
    [Theory]
    [InlineData("Screenshot")]
    [InlineData("Beach, Negative prompt: none")]
    public void ACamerasComment_IsNoPrompt(string comment)
    {
        var words = Encoding.BigEndianUnicode.GetBytes(comment);

        ShouldBeNoPrompt(GenerationDataReader.Read(Write("x.jpg", RecipeTestFiles.JpegWithUserComment(false, "UNICODE\0"u8.ToArray(), words))));
        ShouldBeNoPrompt(GenerationDataReader.Read(Write("x.png", RecipeTestFiles.PngWithExif(RecipeTestFiles.TiffWithUserComment(false, "UNICODE\0"u8.ToArray(), words)))));

        // A PNG's own settings text is no camera's, and one setting is enough for a comment.
        ReadPng(("parameters", comment)).Data.Prompt.Should().NotBeNullOrEmpty();
        GenerationDataReader.Read(Write("y.jpg", RecipeTestFiles.JpegWithUserComment(false, "UNICODE\0"u8.ToArray(),
            Encoding.BigEndianUnicode.GetBytes(comment + "\nSteps: 20")))).Data.Prompt.Should().NotBeNullOrEmpty();

        static void ShouldBeNoPrompt(GenerationRead read)
        {
            ShouldBeEmpty(read, GenerationReadState.NoData);
            (read.Data.Prompt, read.Data.NegativePrompt, read.Data.SourceNote).Should().Be((null, null, null));
        }
    }

    // Each alone tells a settings text from a camera's words.
    [Theory]
    [InlineData("words <lora:ink:0.5>")]
    [InlineData("words\nSteps: ?, VAE: qwen_image_vae.safetensors")]
    [InlineData("words\nSteps: ?, Denoising strength: 0.4")]
    public void ACommentWithOneSetting_IsASettingsText(string comment)
    {
        var read = GenerationDataReader.Read(Write("x.jpg", RecipeTestFiles.JpegWithUserComment(false, "UNICODE\0"u8.ToArray(),
            Encoding.BigEndianUnicode.GetBytes(comment))));

        (read.State, read.Data.Prompt).Should().Be((GenerationReadState.Read, "words"));
    }

    private GenerationRead ReadWithComment(string graph, string comment) => GenerationDataReader.Read(Write("x.png", RecipeTestFiles.PngOfChunks(
        RecipeTestFiles.Chunk("tEXt", [.. "prompt\0"u8, .. Encoding.Latin1.GetBytes(graph)]),
        RecipeTestFiles.Chunk("eXIf", RecipeTestFiles.TiffWithUserComment(false, "UNICODE\0"u8.ToArray(), Encoding.BigEndianUnicode.GetBytes(comment))))));

    // Review round 1: the workflow's settings made the user's own words a prompt.
    [Theory]
    [InlineData("a sampler the readers do not know", """{"1":{"class_type":"UNETLoader","inputs":{"unet_name":"krea.safetensors"}},"2":{"class_type":"LoraLoaderModelOnly","inputs":{"model":["1",0],"lora_name":"ink.safetensors","strength_model":0.8}},"3":{"class_type":"ClownsharKSampler_Beta","inputs":{"model":["2",0],"seed":5}}}""")]
    [InlineData("a prompt they cannot find", """{"1":{"class_type":"KSampler","inputs":{"seed":42,"steps":25,"cfg":6.5,"sampler_name":"euler","positive":["9",0]}},"9":{"class_type":"QwenTextEncodeX","inputs":{"clip":["8",0],"prompt":"a fox"}}}""")]
    public void ACommentBesideAWorkflow_IsNoPromptEither(string why, string graph)
    {
        var read = ReadWithComment(graph, "Holiday favourite");

        read.State.Should().Be(GenerationReadState.Read, why);
        (read.Data.Prompt, read.Data.NegativePrompt).Should().Be((null, null));
        read.ToString().Should().NotContain("Holiday");
        read.Data.Should().BeEquivalentTo(ReadPng(("prompt", graph)).Data, "it is read as if the comment were not there");
    }

    // Review round 1: a prompt and not one setting, and a comment: the prompt was thrown away with it.
    [Fact]
    public void AWorkflowsPrompt_IsKept_WhateverTheCommentSays()
    {
        const string graph = """{"1":{"class_type":"KSampler","inputs":{"positive":["2",0],"seed":["7",0],"steps":["7",1],"cfg":["7",2],"sampler_name":["7",3],"scheduler":["7",4],"model":["8",0]}},"2":{"class_type":"CLIPTextEncode","inputs":{"text":"a red fox","clip":["8",1]}}}""";

        var read = ReadWithComment(graph, "Screenshot");

        (read.State, read.Data.Prompt).Should().Be((GenerationReadState.Read, "a red fox"));
    }

    private const string SwarmUi = """{"sui_image_params": {"prompt": "a red fox <lora:ink:0.8>", "seed": 42, "steps": 20, "cfgscale": 7.0}}""";

    private GenerationRead ReadJpeg(string comment) => GenerationDataReader.Read(Write("x.jpg",
        RecipeTestFiles.JpegWithUserComment(false, "UNICODE\0"u8.ToArray(), Encoding.BigEndianUnicode.GetBytes(comment))));

    // Another program's own format: there is data, and Studio cannot read it. Review round 2: the LoRA tag in the middle made the whole of
    // it a settings text again, shown under "Prompt".
    [Theory]
    [InlineData(SwarmUi)]
    [InlineData("""{"sui_image_params": {"prompt": "a red fox", "seed": 42, "steps": 20}, "sui_extra_data": {"original_prompt": "a red fox <lora:ink:0.8>"}}""")]
    [InlineData("\n {\n  \"prompt\": \"a red fox\", \"steps\": 30,\n  \"note\": \"Steps: 20, Sampler: Euler a\"\n}\n")]
    public void SettingsThatAreJson_AreNeverAPrompt(string json)
    {
        var read = ReadPng(("parameters", json));

        ShouldBeNotReadable(read, isFileFault: false);
        read.Data.Prompt.Should().BeNull();
        read.Data.Loras.Should().BeEmpty();

        var withGraph = ReadPng(("parameters", json), ("prompt", Graph));
        (withGraph.State, withGraph.Data.Prompt).Should().Be((GenerationReadState.Read, "a red fox"));
        withGraph.Data.Loras.Should().ContainSingle().Which.Weight.Should().Be(0.8);
    }

    // JSON that is not quite right (review round 3): with a zero at its end, a byte order mark in front, a comma or a comment too many.
    [Theory]
    [InlineData(SwarmUi + "\0")]
    [InlineData("\uFEFF" + SwarmUi)]
    [InlineData("\u00EF\u00BB\u00BF" + SwarmUi)]
    [InlineData("\uFEFF\r\n " + SwarmUi + " \n\0\0")]
    [InlineData("""{"sui_image_params": {"prompt": "a red fox <lora:ink:0.8>", "steps": 20,},}""")]
    [InlineData("""{/* made by hand */ "sui_image_params": {"prompt": "a red fox <lora:ink:0.8>"}}""")]
    public void SettingsThatAreNearlyJson_AreNoPromptEither(string json)
    {
        var path = Write("x.png", RecipeTestFiles.PngOfChunks(RecipeTestFiles.Chunk("iTXt", [.. "parameters"u8, 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(json)])));

        foreach (var read in new[] { GenerationDataReader.Read(path), ReadJpeg(json.TrimEnd('\0')) })
        {
            ShouldBeNotReadable(read, isFileFault: false);
            read.Data.Prompt.Should().BeNull();
        }
    }

    // As the file has it: a tEXt chunk is Latin-1, and the three bytes of the mark are three letters there.
    [Fact]
    public void AByteOrderMark_InALatin1Chunk_IsNoPromptEither()
    {
        var path = Write("x.png", RecipeTestFiles.PngOfChunks(RecipeTestFiles.Chunk("tEXt", [.. "parameters\0"u8, 0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(SwarmUi), 0])));

        ShouldBeNotReadable(GenerationDataReader.Read(path), isFileFault: false);
    }

    [Fact]
    public void JsonInAComment_IsGenerationData_OnlyWhenItIsSwarmUis()
    {
        ShouldBeNotReadable(ReadJpeg(SwarmUi), isFileFault: false);

        // A phone's own.
        ShouldBeEmpty(ReadJpeg("""{"filter":0,"mirror":false,"sensor_type":"rear","Hdr":"auto","AI_Scene":3}"""), GenerationReadState.NoData);
        ReadWithComment(Graph, """{"filter":0}""").Data.Should().BeEquivalentTo(ReadPng(("prompt", Graph)).Data);
    }

    // There was something under that name, and it is no text: that is not nothing.
    [Theory]
    [InlineData("prompt", GenerationReadState.NotReadable)]
    [InlineData("parameters", GenerationReadState.NotReadable)]
    [InlineData("workflow", GenerationReadState.NoData)]
    public void AFlaggedTextThatIsNone_IsNotSaidToBeNoData(string key, GenerationReadState state)
    {
        var path = Write("x.png", RecipeTestFiles.PngOfChunks(RecipeTestFiles.Chunk("iTXt", [.. Encoding.UTF8.GetBytes(key), 0, 1, 0, 0, 0, 0x4B, 0x54, 0x28, 0x4A, 0x01, 0x51])));

        var read = GenerationDataReader.Read(path);

        (read.State, read.IsFileFault, read.Data.Prompt).Should().Be((state, false, null));
    }

    // Review round 2: "No generation data", and that was kept.
    [Fact]
    public void AWorkflowThatIsTooLong_IsNotSaidToBeNone()
    {
        var path = Write("x.png", RecipeTestFiles.PngOfChunks(
            RecipeTestFiles.Chunk("tEXt", [.. "prompt\0"u8, .. new byte[PngChunkReader.MaxTextBytes]])));
        ShouldBeNotReadable(GenerationDataReader.Read(path), isFileFault: false);

        path = Write("y.png", RecipeTestFiles.PngOfChunks(
            RecipeTestFiles.Chunk("tEXt", [.. "prompt\0"u8, .. new byte[PngChunkReader.MaxTextBytes]]),
            RecipeTestFiles.Chunk("tEXt", [.. "parameters\0"u8, .. Encoding.Latin1.GetBytes(SettingsText)])));
        GenerationDataReader.Read(path).State.Should().Be(GenerationReadState.Read);
    }

    [Fact]
    public void APromptThatOnlyLooksLikeJson_IsAPrompt()
    {
        ReadPng(("parameters", "{red|blue} fox")).Data.Prompt.Should().Be("{red|blue} fox");
        ReadPng(("parameters", "{red|blue} fox\nSteps: 20, Seed: 5")).Data.Steps.Should().Be(20);
        ReadPng(("parameters", "[1, 2]")).Data.Prompt.Should().Be("[1, 2]");
    }

    // Review round 1: "1,5" was read as 15.
    [Fact]
    public void ANumberWithAComma_IsNoValue_NeverAnotherOne()
    {
        var read = ReadPng(("parameters", "a cat\nSteps: 20, CFG scale: 1,5, Distilled CFG Scale: 3,5, Denoising strength: 0,4, Seed: 5"));

        (read.Data.Steps, read.Data.Seed).Should().Be((20, 5));
        (read.Data.Cfg, read.Data.Guidance, read.Denoise).Should().Be((null, null, null));
        (ReadPng(("parameters", "a cat\nSteps: 20, CFG scale: 1.5")).Data.Cfg).Should().Be(1.5);
    }

    [Fact]
    public void ANumberThatIsNone_IsNoData()
    {
        ReadPng(("parameters", "Steps: ?, CFG scale: NaN, Denoising strength: Infinity")).State.Should().Be(GenerationReadState.NoData);
    }

    [Fact]
    public void ABlankPrompt_IsNoData()
    {
        ReadPng(("parameters", "Negative prompt:  ")).State.Should().Be(GenerationReadState.NoData);
    }

    [Theory]
    [InlineData("x.webp", new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x20 })]
    [InlineData("x.mp4", new byte[] { 0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D })]
    [InlineData("x.webm", new byte[] { 0x1A, 0x45, 0xDF, 0xA3 })]
    [InlineData("no-picture.png", new byte[] { 0x68, 0x65, 0x6C, 0x6C, 0x6F })]
    [InlineData("empty.png", new byte[] { })]
    public void AKindNoReaderIsFor_SaysSo(string name, byte[] bytes)
    {
        ShouldBeEmpty(GenerationDataReader.Read(Write(name, bytes)), GenerationReadState.KindNotRead);
    }

    private static void ShouldBeEmpty(GenerationRead read, GenerationReadState state)
    {
        read.State.Should().Be(state);
        read.Error.Should().BeNull();
        read.Denoise.Should().BeNull();
        read.Data.Source.Should().Be(RecipeDataSource.None);
    }

    [Fact]
    public void AFileHeldOpenByAnotherProgram_IsNotReadable_AndIsReadOnceItIsFree()
    {
        var path = Write("x.png", RecipeTestFiles.PngWithText(("parameters", SettingsText)));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var read = GenerationDataReader.Read(path);
            ShouldBeNotReadable(read, isFileFault: true);
            read.Error.Should().Contain("'x.png'").And.NotContain(Path.GetFileName(_dir), "it is said on the screen");
            read.Data.ReadError.Should().Be(read.Error);
        }

        GenerationDataReader.Read(path).State.Should().Be(GenerationReadState.Read);
    }

    [Fact]
    public void AFileThatIsGone_OrAPathThatIsNone_IsNotReadable()
    {
        ShouldBeNotReadable(GenerationDataReader.Read(Path.Combine(_dir, "gone.png")), isFileFault: true);
        ShouldBeNotReadable(GenerationDataReader.Read(_dir), isFileFault: true);
        ShouldBeNotReadable(GenerationDataReader.Read(_dir + Path.DirectorySeparatorChar), isFileFault: true);
        ShouldBeNotReadable(GenerationDataReader.Read(""), isFileFault: true);
        ShouldBeNotReadable(GenerationDataReader.Read(Path.Combine(_dir, "a\0b.png")), isFileFault: true);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[1, 2]")]
    [InlineData("""{"1":{"class_type":"KSampler","inputs":{"cfg":NaN}}}""")] // ComfyUI writes a bare NaN; it is no JSON (a known limit)
    public void AGraphThatIsNoJson_IsNotReadable_UnlessTheTextFillsIn(string graph)
    {
        var alone = ReadPng(("prompt", graph));
        ShouldBeNotReadable(alone, isFileFault: false);
        alone.Error.Should().StartWith("The ComfyUI workflow in the file could not be read (");

        var read = ReadPng(("prompt", graph), ("parameters", SettingsText));
        read.State.Should().Be(GenerationReadState.Read);
        read.Error.Should().BeNull();
        read.Data.Prompt.Should().Be("a cat, studio");
        read.Data.ReadError.Should().NotBeNullOrEmpty();
    }

    // Half of a character that takes two: it is JSON, and .NET cannot make a text of it.
    [Fact]
    public void ANameThatIsNoText_IsAFaultOfTheData_NotOfTheFile()
    {
        ShouldBeNotReadable(ReadPng(("prompt", "{\"\\ud800\":{\"class_type\":\"KSampler\",\"inputs\":{}}}")), isFileFault: false);
        ShouldBeNotReadable(ReadPng(("parameters", "{\"\\ud800\":1}")), isFileFault: false);
    }

    [Fact]
    public void AGraphAReaderThrowsOn_IsNotReadable()
    {
        var read = ReadPng(("prompt", """{"1":5}"""));

        ShouldBeNotReadable(read, isFileFault: false);
        read.Error.Should().StartWith("The generation data in the file could not be read (");
        read.Data.Format.Should().Be(RecipeFileFormat.Png);
    }

    private static void ShouldBeNotReadable(GenerationRead read, bool isFileFault)
    {
        read.IsFileFault.Should().Be(isFileFault);
        read.State.Should().Be(GenerationReadState.NotReadable);
        read.Error.Should().NotBeNullOrWhiteSpace();
        read.Denoise.Should().BeNull();
        read.Data.Source.Should().Be(RecipeDataSource.None);
    }

    [Fact]
    public async Task APngWithABrokenChunkLength_GivesWhatStandsBeforeIt()
    {
        var path = Write("x.png", RecipeTestFiles.PngOfChunks(
            RecipeTestFiles.Chunk("tEXt", [.. "parameters"u8, 0, .. Encoding.Latin1.GetBytes(SettingsText)]),
            RecipeTestFiles.Chunk("tEXt", "prompt\0{}"u8.ToArray(), 0xFFFFFFF4)));

        var read = await Task.Factory.StartNew(() => GenerationDataReader.Read(path), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(20));

        read.State.Should().Be(GenerationReadState.Read);
        read.Data.Prompt.Should().Be("a cat, studio");
    }
}
