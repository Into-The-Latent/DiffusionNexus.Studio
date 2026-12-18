using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Downloads.Civitai;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Civitai.CivitaiFixtures;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>From Civitai's answer to the library's plain data.</summary>
public sealed class CivitaiLoraMapperTests
{
    [Fact]
    public void Mapper_TakesWhatTheLibraryStores()
    {
        var model = Model();
        var lora = CivitaiLoraMapper.ToLora(model, model.ModelVersions.Single(v => v.Id == V1));

        lora.Model.Should().BeEquivalentTo(new
        {
            CivitaiModelId = ModelId,
            Name = "Mihaila Krea",
            Type = "LORA",
            IsNsfw = false,
            DescriptionHtml = "<p>OC lora</p>",
            Creator = new LoraCreatorInfo("kestinek", "https://image.civitai.com/avatar/kestinek.jpeg"),
            Tags = new[] { "character", "woman" },
        }, o => o.ExcludingMissingMembers());
        lora.Version.Name.Should().Be("V1");
        lora.Version.BaseModel.Should().Be("Krea 2");
        lora.Version.TriggerWords.Should().Equal("mihaila");
        lora.Version.Pictures.Select(p => (p.NsfwLevel, p.Width, p.IsVideo)).Should().Equal((NsfwLevel.R, 768, false), (NsfwLevel.PG, 768, false));
        lora.Version.Pictures[1].Prompt.Should().Be("a woman");
        lora.Version.Pictures[1].Seed.Should().Be(42);
        lora.File.Should().BeEquivalentTo(new
        {
            CivitaiFileId = V1File,
            Name = "Mihaila Krea V1.safetensors",
            SizeBytes = (long)Math.Round(223231.3515625 * 1024),
            Sha256 = V1Sha,
            AutoV2 = "5B4CD3D7DB",
            Crc32 = "AE78958B",
            DownloadUrl = "https://civitai.com/api/download/models/3198110",
            LocalPath = (string?)null,
        }, o => o.ExcludingMissingMembers());
    }

    [Fact]
    public void Mapper_AnNsfwModel_IsMarked()
    {
        // Flagged by the creator.
        var flagged = Model(nsfw: true);
        CivitaiLoraMapper.ToLora(flagged, flagged.ModelVersions[0]).Model.IsNsfw.Should().BeTrue();

        // Not flagged, but nothing safe to show anywhere (CivitaiNsfw): marked too, so SFW mode hides its card.
        var adultOnly = Model() with { ModelVersions = [Model().ModelVersions[0] with { Images = [Model().ModelVersions[0].Images[0]] }] };
        CivitaiLoraMapper.ToLora(adultOnly, adultOnly.ModelVersions[0]).Model.IsNsfw.Should().BeTrue();

        // A safe picture somewhere on the page: not marked.
        CivitaiLoraMapper.ToLora(Model(), Model().ModelVersions[0]).Model.IsNsfw.Should().BeFalse();
    }
}
