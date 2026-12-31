using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Tests.Support;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Training;

/// <summary>What was different between two trainings (#159).</summary>
public class TrainingSettingsTests
{
    private static JsonObject Config(string process) => JsonNode.Parse($$$"""{"job":"extension","config":{"name":"{{{Guid.NewGuid()}}}","process":[{{{process}}}]}}""")!.AsObject();

    private static string[] Rows(params string[] processes) => Rows(false, processes);

    private static string[] Rows(bool hidePaths, params string[] processes) =>
        [.. TrainingSettings.Compare([.. processes.Select(Config)], hidePaths).Select(r => $"{r.Name}: {string.Join(" | ", r.Values.Select(v => v ?? "-"))}")];

    [Fact]
    public void OnlyWhatDiffers_ByNamesAPersonKnows_TheMostImportantFirst() => Rows(
            """{"network":{"type":"lora","linear":16,"linear_alpha":16},"train":{"steps":2000,"lr":0.0001,"optimizer":"adamw8bit"},"model":{"arch":"flux"}}""",
            """{"network":{"type":"lora","linear":32,"linear_alpha":16},"train":{"steps":3000,"lr":0.0004,"optimizer":"adamw8bit"},"model":{"arch":"flux"}}""")
        .Should().Equal("Steps: 2,000 | 3,000", "Learning rate: 0.0001 | 0.0004", "Rank: 16 | 32");

    [Fact]
    public void ThreeOfThem_AndOneIsDifferent() => Rows("""{"train":{"lr":0.0001}}""", """{"train":{"lr":0.0001}}""", """{"train":{"lr":0.0002}}""").Should().Equal("Learning rate: 0.0001 | 0.0001 | 0.0002");

    // Studio does not know every setting of every model.
    [Fact]
    public void ASettingWithoutAName_IsShownUnderItsOwn() => Rows("""{"train":{"min_snr_gamma":5,"a":{"b":true}}}""", """{"train":{"a":{"b":false}}}""").Should().Equal("train.a.b: On | Off", "train.min_snr_gamma: 5 | -");

    [Theory]
    [InlineData("""{"train":{"lr":0.0001}}""", """{"train":{"lr":1e-4}}""")]
    [InlineData("""{"train":{"steps":3000}}""", """{"train":{"steps":3000.0}}""")]
    [InlineData("""{"train":{"lr":0.0001}}""", """{"train":{"lr":"1e-4"}}""")]
    [InlineData("""{"model":{"name_or_path":"D:/a/m"}}""", """{"model":{"name_or_path":"D:\\a\\m"}}""")]
    [InlineData("""{"network":{"rank":16,"linear":4,"alpha":8}}""", """{"network":{"linear":16,"linear_alpha":8}}""")]
    [InlineData("""{"network":{"linear_alpha":16,"alpha":8}}""", """{"network":{"linear_alpha":16}}""")]
    [InlineData("""{"datasets":[{"resolution":[512,1024]}]}""", """{"datasets":[{"resolution":[1024,512]}]}""")]
    [InlineData("""{"trigger_word":null,"network":{"a":{}},"datasets":[{"controls":[],"mask_path":""}]}""", """{"datasets":[{}]}""")]
    public void TheSameWrittenInAnotherWay_IsTheSame(string one, string other) => Rows(one, other).Should().BeEmpty();

    [Fact]
    public void WhatAlwaysDiffers_OrIsShownElsewhere_SaysNothing() => Rows(
            """{"type":"diffusion_trainer","training_folder":"D:\\out","sqlite_db_path":"a","device":"cuda","performance_log_every":1,"logging":{"log_every":1},"datasets":[{"folder_path":"D:\\a","dataset_path":"x"}],"sample":{"samples":[{"prompt":"a"}],"prompts":["a"]}}""",
            """{"type":"sd_trainer","training_folder":"D:\\other","sqlite_db_path":"b","device":"cuda:0","performance_log_every":2,"logging":{"log_every":2},"datasets":[{"folder_path":"D:\\b"}],"sample":{"samples":[{"prompt":"b"},{"prompt":"c"}],"prompts":["b"]}}""")
        .Should().BeEmpty();

    [Fact]
    public void TheSizesOfThePictures_StandInOneRow() => Rows("""{"datasets":[{"resolution":[512,768]}]}""", """{"datasets":[{"resolution":[1024]}]}""").Should().Equal("Picture sizes: 512, 768 | 1024");

    // The same folder in two entries, one for each size, is a way many use.
    [Fact]
    public void SeveralEntriesOfPictures_AreToldApart() => Rows(
            """{"datasets":[{"resolution":[512],"num_repeats":1},{"resolution":[1024],"num_repeats":1}]}""",
            """{"datasets":[{"resolution":[512],"num_repeats":1},{"resolution":[768],"num_repeats":2}]}""")
        .Should().Equal("Picture sizes (2): 1024 | 768", "Repeats (2): 1 | 2");

    [Fact]
    public void APath_IsShownByItsLastPart_AndInSfwModeNotAtAll()
    {
        string[] both = ["""{"network":{"pretrained_lora_path":"D:\\loras\\one.safetensors"}}""", """{"network":{"pretrained_lora_path":"D:\\loras\\two.safetensors"}}"""];

        Rows(both).Should().Equal("Goes on from the LoRA: one.safetensors | two.safetensors");
        Rows(true, both).Should().Equal("Goes on from the LoRA: File 1 on this PC | File 2 on this PC");
    }

    // Else a row would say that nothing is different.
    [Fact]
    public void TwoPathsWithTheSameLastPart_AreShownWhole() =>
        Rows("""{"model":{"name_or_path":"D:\\a\\m"}}""", """{"model":{"name_or_path":"D:\\b\\m"}}""").Should().Equal(@"Model: D:\a\m | D:\b\m");

    [Fact]
    public void AModelsNameOnHuggingFace_IsNoPath() =>
        Rows(true, """{"model":{"name_or_path":"maker/one"}}""", """{"model":{"name_or_path":"maker/two"}}""").Should().Equal("Model: maker/one | maker/two");

    // A trigger word is a word, whatever it looks like.
    [Fact]
    public void AWordThatLooksLikeANumber_StaysAsItIs() => Rows("""{"trigger_word":"1e4"}""", """{"trigger_word":"10000"}""").Should().Equal("Trigger word: 1e4 | 10000");

    [Theory]
    [InlineData("output/secret/a.pt")]
    [InlineData("./secret")]
    [InlineData("uint3|D:/x/secret")]
    [InlineData(@"loras\secret")]
    [InlineData("secret.safetensors")]
    [InlineData("secret.gguf")]
    [InlineData("https://some.where/files/secret.safetensors?download=true")]
    public void WhateverMayNameAFile_IsNotShownInSfwMode(string value) =>
        TrainingSettings.Compare([Config($$$"""{"a":{{{System.Text.Json.JsonSerializer.Serialize(value)}}}}"""), Config("{}")], hidePaths: true).Should().ContainSingle().Which.Values.Should().Equal("A file on this PC", null);

    [Theory]
    [InlineData("""{"trigger_word":"a/b/c"}""", "a/b/c")]
    [InlineData("""{"model":{"name_or_path":"https://huggingface.co/maker/one"}}""", "https://huggingface.co/maker/one")]
    public void WhatNamesNoFile_IsShownInSfwModeToo(string process, string shown) =>
        TrainingSettings.Compare([Config(process), Config("{}")], hidePaths: true).Should().ContainSingle().Which.Values.Should().Equal(shown, null);

    // They may come from the job of an NSFW set the training was made from.
    [Theory]
    [InlineData("""{"datasets":[{"default_caption":"a secret/other/one"}]}""", """{"datasets":[{"default_caption":"another"}]}""")]
    [InlineData("""{"sample":{"neg":"a secret"}}""", """{"sample":{"neg":"another"}}""")]
    public void WhatSomebodyWrote_IsOnlyToldApartInSfwMode(string one, string other)
    {
        TrainingSettings.Compare([Config(one), Config(other)], hidePaths: true).Should().ContainSingle().Which.Values.Should().Equal("Text 1", "Text 2");
        TrainingSettings.Compare([Config(one), Config("{}")], hidePaths: true).Should().ContainSingle().Which.Values.Should().Equal("A text", null);
        TrainingSettings.Compare([Config(one), Config(other)]).Should().ContainSingle().Which.Values.Should().Contain("another");
    }

    // Two that are not the same must not look so.
    [Fact]
    public void ListsInsideAnEntryOfPictures_KeepAllTheyHold() => Rows(
            """{"datasets":[{"a":[{"b":1},{"b":2}]},{"a":[{"b":3}]}]}""",
            """{"datasets":[{"a":[{"b":1},{"b":9}]},{"a":[{"b":3}]}]}""")
        .Should().Equal("datasets.a.2.b: 2 | 9");

    [Fact]
    public void HalfACharacter_BreaksNothing()
    {
        var inName = JsonNode.Parse("""{"config":{"process":[{"\ud83d":1}]}}""")!.AsObject();

        Rows("""{"trigger_word":"a\ud83d"}""", "{}").Should().Equal("Trigger word: A text that cannot be read | -");
        TrainingSettings.IsUsable(inName).Should().BeFalse();
        TrainingSettings.IsUsable(Config("{}")).Should().BeTrue();
        TrainingSettings.Compare([inName, Config("""{"a":1}"""), Config("""{"a":2}""")]).Should().ContainSingle().Which.Values.Should().Equal(null, "1", "2");
    }

    [Fact]
    public void OneNobodyKnows_IsNotCompared()
    {
        JsonObject?[] configs = [Config("""{"train":{"steps":1}}"""), null, Config("""{"train":{"steps":2}}""")];

        TrainingSettings.Compare(configs).Should().ContainSingle().Which.Values.Should().Equal("1", null, "2");
        TrainingSettings.Compare(configs[..2]).Should().BeEmpty();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"config":[]}""")]
    [InlineData("""{"config":{"process":{}}}""")]
    [InlineData("""{"config":{"process":[1]}}""")]
    [InlineData("""{"config":{"process":[{"train":7,"datasets":"x","sample":[1,{"a":2}],"model":null}]}}""")]
    public void WhateverStandsThere_NothingBreaks(string json)
    {
        var compare = () => TrainingSettings.Compare([JsonNode.Parse(json)!.AsObject(), Config("""{"train":{"steps":1}}""")]);

        compare.Should().NotThrow();
    }

    [Fact]
    public void TheFileOfTheTraining_IsRead()
    {
        using var temp = new DatasetFolder();
        TrainingSettings.Read(temp.Root).Should().BeNull("nothing was started yet");
        TrainingSettings.Read(Path.Combine(temp.Root, "gone")).Should().BeNull();

        var file = Path.Combine(temp.Root, ".job_config.json");
        File.WriteAllText(file, """{"config":{"name":"a"}}""");
        TrainingSettings.Read(temp.Root)!["config"]!["name"]!.GetValue<string>().Should().Be("a");

        foreach (var broken in new[] { "", "{", "[1]", "null", """{"config":{"process":[{"a":1,"a":2}]}}""", """{"config":{"process":[{"\ud83d":1}]}}""" })
        {
            File.WriteAllText(file, broken);
            TrainingSettings.Read(temp.Root).Should().BeNull(broken);
        }
    }
}
