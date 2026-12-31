using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Writing a dataset's settings file: the one value that changed, and everything else as it was.</summary>
public sealed class DatasetSettingsFileTests : IDisposable
{
    private const string Full = """
        { "CategoryOrder": 1, "Type": 0, "CurrentVersion": 2,
          "VersionDescriptions": { "1": "one", "2": "two" }, "VersionBranchedFrom": { "2": 1 },
          "VersionNsfwFlags": { "1": false, "2": false },
          "TrainingRuns": { "1": [ { "Name": "first", "TrainingSteps": 3000, "FutureField": { "a": [1, 2.50] } } ], "2": [] },
          "FutureKey": { "x": null } }
        """;

    private readonly DatasetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string ConfigPath => _folder.PathOf("set", ".dataset", "config.json");

    private JsonObject Document => JsonNode.Parse(File.ReadAllText(ConfigPath))!.AsObject();

    private void Update(Action<DatasetSettingsChange> change) => DatasetSettingsFile.Update(_folder.PathOf("set"), change);

    // By its folder alone: a LoRA that was trained on it asks this way.
    [Theory]
    [InlineData("V1", "1", true)]
    [InlineData("V1", "2", false)]
    [InlineData("V2", "2", true)]
    [InlineData("V2", "1", false)]
    [InlineData("v12", "12", true)]
    [InlineData(".", "1", true)]
    [InlineData(".", "2", false)]
    public void TheMark_IsTheVersionsOwn(string folder, string marked, bool isNsfw)
    {
        _folder.Settings("set", $$"""{ "VersionNsfwFlags": { "{{marked}}": true } }""");

        DatasetSettingsFile.IsMarkedNsfw(Path.Combine(_folder.PathOf("set"), folder)).Should().Be(isNsfw);
        DatasetSettingsFile.IsMarkedNsfw(Path.Combine(_folder.PathOf("set"), folder) + "\\").Should().Be(isNsfw);
    }

    [Fact]
    public void AChange_KeepsEverythingElse()
    {
        _folder.Settings("set", Full);
        var expected = JsonNode.Parse(Full)!.AsObject();
        expected["VersionNsfwFlags"]!["2"] = true;

        Update(c => c.SetNsfw(2, true));

        JsonNode.DeepEquals(Document, expected).Should().BeTrue(Document.ToJsonString());
    }

    [Fact]
    public void EveryValue_HasTheOldAppsShape()
    {
        _folder.Folder("set");

        Update(c =>
        {
            c.SetCategory(2);
            c.SetType(DatasetType.Video);
            c.SetDescription(1, "für Flux");
            c.AddVersion(2, madeFrom: 1, nsfw: true);
        });

        var document = Document;
        document["CategoryOrder"]!.GetValue<int>().Should().Be(2);
        document["Type"]!.GetValue<int>().Should().Be(1);
        document["VersionDescriptions"]!["1"]!.GetValue<string>().Should().Be("für Flux");
        document["VersionBranchedFrom"]!["2"]!.GetValue<int>().Should().Be(1);
        document["VersionNsfwFlags"]!["2"]!.GetValue<bool>().Should().BeTrue();
        document["CurrentVersion"]!.GetValue<int>().Should().Be(2);
        File.ReadAllBytes(ConfigPath)[0].Should().Be((byte)'{', "no byte order mark");
        _folder.Names("set", ".dataset").Should().Equal("config.json");
    }

    [Fact]
    public void ClearedValues_AreReallyGone()
    {
        _folder.Settings("set", """{ "CategoryId": 2, "CategoryOrder": 1, "Type": 0, "VersionDescriptions": { "1": "one" } }""");

        Update(c =>
        {
            c.SetCategory(null);
            c.SetType(null);
            c.SetDescription(1, "");
        });

        var read = DatasetSettingsFile.Read(_folder.PathOf("set"));
        (read.Category, read.Type, read.Descriptions.Count).Should().Be((null, null, 0), "the older category key must not bring the category back");
    }

    [Fact]
    public void RemoveVersion_ForgetsItEverywhere()
    {
        _folder.Settings("set", Full);

        Update(c => c.RemoveVersion(1, current: 2, forGood: true));

        var document = Document;
        foreach (var key in new[] { "VersionDescriptions", "VersionNsfwFlags", "TrainingRuns" })
            document[key]!.AsObject().Select(p => p.Key).Should().Equal(["2"], key);
        document["VersionBranchedFrom"]!["2"]!.GetValue<int>().Should().Be(1, "V2 was still made from V1");
        document["CurrentVersion"]!.GetValue<int>().Should().Be(2);
    }

    [Fact]
    public void TheOlderFile_IsReplacedOnTheFirstChange()
    {
        _folder.Write(@"set\.dataset.json", """{ "CategoryId": 1, "Description": "old words", "Other": 5 }""");

        Update(c => c.SetType(DatasetType.Image));

        File.Exists(_folder.PathOf("set", ".dataset.json")).Should().BeFalse();
        var read = DatasetSettingsFile.Read(_folder.PathOf("set"));
        (read.Category, read.Type, read.Descriptions[1]).Should().Be((1, DatasetType.Image, "old words"));
        Document["Other"]!.GetValue<int>().Should().Be(5);
    }

    // The single description of an older file is V1's. Clearing it must not let the old key bring it back.
    [Fact]
    public void TheOlderDescription_CanBeCleared()
    {
        _folder.Settings("set", """{ "Description": "old words" }""");

        Update(c => c.SetDescription(1, ""));

        DatasetSettingsFile.Read(_folder.PathOf("set")).Descriptions.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("[]")]
    [InlineData("")]
    public void ADamagedFile_IsNeverReplaced(string content)
    {
        _folder.Settings("set", content);

        var update = () => Update(c => c.SetType(DatasetType.Image));

        update.Should().Throw<DatasetFileException>();
        File.ReadAllText(ConfigPath).Should().Be(content);
        _folder.Names("set", ".dataset").Should().Equal("config.json");
    }

    [Fact]
    public void ALockedFile_IsNotChanged_AndNothingIsLeftBehind()
    {
        _folder.Settings("set", Full);
        using (new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var update = () => Update(c => c.SetType(DatasetType.Video));
            update.Should().Throw<DatasetFileException>();
        }

        File.ReadAllText(ConfigPath).Should().Be(Full);
        _folder.Names("set", ".dataset").Should().Equal("config.json");
    }

    [Fact]
    public void AValueOfTheWrongKind_IsReplacedWhenItIsChanged()
    {
        _folder.Settings("set", """{ "VersionNsfwFlags": [] }""");

        Update(c => c.SetNsfw(1, true));

        Document["VersionNsfwFlags"]!["1"]!.GetValue<bool>().Should().BeTrue();
    }
}
