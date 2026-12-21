using System.Text.Json;
using DiffusionNexus.Studio.Civitai.Models;
using FluentAssertions;

namespace DiffusionNexus.Studio.Civitai.Tests;

/// <summary>
/// A file's metadata keeps the words Civitai sent (#46 review round 1): an unknown precision (nf4) still reads as before in
/// the enum, and a label can leave it out instead of calling it fp16.
/// </summary>
public class CivitaiFileMetadataTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new TolerantEnumConverterFactory() },
    };

    private static CivitaiFileMetadata Read(string json) => JsonSerializer.Deserialize<CivitaiFileMetadata>(json, Options)!;

    [Fact]
    public void KnownWords_ReadAsTheEnum_AndAreKnown()
    {
        var metadata = Read("""{"fp":"fp8","size":"pruned","format":"GGUF"}""");

        (metadata.Fp, metadata.Size, metadata.Format).Should().Be((CivitaiFloatingPoint.fp8, CivitaiFileSize.pruned, CivitaiFileFormat.GGUF));
        (metadata.FpIsKnown, metadata.SizeIsKnown, metadata.FormatIsKnown).Should().Be((true, true, true));
    }

    [Fact]
    public void AnUnknownWord_ReadsAsBefore_ButIsNotKnown()
    {
        var metadata = Read("""{"fp":"nf4","size":"tiny","format":"Core ML"}""");

        metadata.Fp.Should().Be(CivitaiFloatingPoint.fp16, "older code reads what it read before");
        metadata.FpWord.Should().Be("nf4");
        (metadata.FpIsKnown, metadata.SizeIsKnown, metadata.FormatIsKnown).Should().Be((false, false, false));
    }

    [Fact]
    public void MissingWords_AreNull()
    {
        var metadata = Read("{}");

        (metadata.Fp, metadata.Size, metadata.Format).Should().Be((null, null, null));
        metadata.FpIsKnown.Should().BeFalse();
    }

    [Fact]
    public void ANumberOrAnObject_DoesNotBreakTheFile()
    {
        var metadata = Read("""{"fp":1,"size":{"x":1},"format":null}""");

        metadata.Fp.Should().Be(CivitaiFloatingPoint.fp32);
        metadata.Size.Should().BeNull();
    }

    [Fact]
    public void SetInCode_RoundTrips()
    {
        var metadata = new CivitaiFileMetadata { Fp = CivitaiFloatingPoint.bf16, Format = CivitaiFileFormat.SafeTensor };

        var again = Read(JsonSerializer.Serialize(metadata, Options));

        again.Should().Be(metadata);
        again.Fp.Should().Be(CivitaiFloatingPoint.bf16);
    }
}
