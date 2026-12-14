using System.Text.Json;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>
/// What Studio writes, read the way the old app reads it. The classes are copies of the old app's
/// (<c>DatasetMetadata</c>, <c>TrainingRunInfo</c>, the parser in <c>ImageRatingStore</c>): a change of the format that
/// only Studio understands fails here.
/// </summary>
public sealed class OldAppContractTests : IDisposable
{
    private readonly DatasetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private sealed class DatasetMetadata
    {
        public int? CategoryOrder { get; set; }
        public string? Description { get; set; }
        public OldDatasetType? Type { get; set; }
        public int CurrentVersion { get; set; } = 1;
        public Dictionary<int, string?> VersionDescriptions { get; set; } = new();
        public Dictionary<int, int> VersionBranchedFrom { get; set; } = new();
        public Dictionary<int, bool> VersionNsfwFlags { get; set; } = new();
        public Dictionary<int, List<TrainingRunInfo>> TrainingRuns { get; set; } = new();
        public int? CategoryId { get; set; }
    }

    private enum OldDatasetType
    {
        Image = 0,
        Video = 1,
        Instruction = 2
    }

    private sealed class TrainingRunInfo
    {
        public string Name { get; set; } = string.Empty;
        public int? TrainingSteps { get; set; }
    }

    private enum ImageRatingStatus
    {
        Unrated,
        Approved,
        Rejected
    }

    [Fact]
    public void Settings_StudioWrote_TheOldAppReads()
    {
        // As the old app writes it, training runs included.
        _folder.Settings("set", JsonSerializer.Serialize(new DatasetMetadata
        {
            CategoryOrder = 0, Type = OldDatasetType.Image,
            TrainingRuns = { [1] = [new TrainingRunInfo { Name = "first", TrainingSteps = 3000 }] }
        }, new JsonSerializerOptions { WriteIndented = true }));

        DatasetSettingsFile.Update(_folder.PathOf("set"), c =>
        {
            c.SetCategory(2);
            c.SetType(DatasetType.Instruction);
            c.SetDescription(1, "für \"Flux\"");
            c.SetNsfw(1, true);
            c.AddVersion(2, madeFrom: 1, nsfw: true);
        });

        var read = JsonSerializer.Deserialize<DatasetMetadata>(File.ReadAllText(_folder.PathOf("set", ".dataset", "config.json")))!;
        (read.CategoryOrder, read.Type, read.CurrentVersion).Should().Be((2, OldDatasetType.Instruction, 2));
        read.VersionDescriptions[1].Should().Be("für \"Flux\"");
        read.VersionBranchedFrom.Should().Equal(new Dictionary<int, int> { [2] = 1 });
        read.VersionNsfwFlags.Should().Equal(new Dictionary<int, bool> { [1] = true, [2] = true });
        read.TrainingRuns[1].Should().ContainSingle().Which.TrainingSteps.Should().Be(3000);
    }

    [Fact]
    public void Ratings_StudioWrote_TheOldAppReads()
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Write(@"set\V1\b.png");

        DatasetRatings.Set(_folder.PathOf("set", "V1"),
            new Dictionary<string, ImageRating> { ["a.png"] = ImageRating.Ready, ["b.png"] = ImageRating.Trash });

        using var document = JsonDocument.Parse(File.ReadAllText(_folder.PathOf("set", "V1", ".ratings.json")));
        var read = new Dictionary<string, ImageRatingStatus>();
        foreach (var property in document.RootElement.GetProperty("ratings").EnumerateObject())
        {
            Enum.TryParse(property.Value.GetString()?.Trim(), ignoreCase: true, out ImageRatingStatus status).Should().BeTrue();
            read[property.Name] = status;
        }

        read.Should().Equal(new Dictionary<string, ImageRatingStatus> { ["a.png"] = ImageRatingStatus.Approved, ["b.png"] = ImageRatingStatus.Rejected });
    }
}
