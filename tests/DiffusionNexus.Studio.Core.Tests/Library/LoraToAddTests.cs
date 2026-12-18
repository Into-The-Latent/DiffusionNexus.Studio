using System.Text.Json;
using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>
/// The download queue keeps a <see cref="LoraToAdd"/> as JSON (a job's payload) from the moment the download is asked for
/// until its file has arrived, also across a restart; only then is the path set.
/// </summary>
public class LoraToAddTests
{
    [Fact]
    public void It_comes_back_from_json_whole_without_a_path_and_takes_one_later()
    {
        var lora = new LoraToAdd(
            new LoraModelInfo
            {
                CivitaiModelId = 100,
                Name = "Plastic Toy World",
                Type = "LORA",
                IsNsfw = true,
                Creator = new LoraCreatorInfo("kestinek"),
                Tags = ["style"],
            },
            new LoraVersionInfo
            {
                CivitaiVersionId = 1001,
                Name = "v2.0",
                BaseModel = "Krea 2",
                PublishedAt = new DateTimeOffset(2026, 8, 9, 15, 12, 32, TimeSpan.Zero),
                TriggerWords = ["plastoy"],
                Pictures = [new LoraPictureInfo { Url = "https://image.civitai.com/x/1.jpeg", NsfwLevel = NsfwLevel.R, IsVideo = false, Seed = 42 }],
            },
            new LoraFileInfo { CivitaiFileId = 6001, Name = "toy.safetensors", SizeBytes = 228_588_904, Sha256 = "AB" });

        var back = JsonSerializer.Deserialize<LoraToAdd>(JsonSerializer.Serialize(lora))!;

        back.Model.Should().BeEquivalentTo(lora.Model);
        back.Version.Should().BeEquivalentTo(lora.Version);
        back.File.Should().Be(lora.File);
        back.File.LocalPath.Should().BeNull();

        var arrived = back with { File = back.File with { LocalPath = @"D:\Loras\toy.safetensors" } };
        arrived.File.LocalPath.Should().Be(@"D:\Loras\toy.safetensors");
    }
}
