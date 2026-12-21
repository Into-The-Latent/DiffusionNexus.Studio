using DiffusionNexus.Studio.Downloads.HuggingFace;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.HuggingFace;

/// <summary>A pasted Hugging Face link read into the one file it names (#46).</summary>
public sealed partial class HuggingFaceLinkTests
{
    [Theory]
    [InlineData("https://huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    [InlineData("https://huggingface.co/Comfy-Org/z_image/resolve/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    [InlineData("https://huggingface.co/Comfy-Org/z_image/raw/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    [InlineData("https://huggingface.co/Comfy-Org/z_image/resolve/main/split_files/text_encoders/qwen_3_4b.safetensors?download=true")]
    [InlineData("https://huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors#L1")]
    [InlineData("https://www.huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    [InlineData("http://huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    [InlineData("huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    [InlineData("  HUGGINGFACE.CO/Comfy-Org/z_image/BLOB/main/split_files/text_encoders/qwen_3_4b.safetensors  ")]
    public void Parse_AFileLink_GivesRepositoryRevisionAndPath(string link)
    {
        HuggingFaceLink.KindOf(link).Should().Be(HuggingFaceLinkKind.File);

        var file = HuggingFaceLink.Parse(link)!;

        file.Should().Be(new HuggingFaceFile("Comfy-Org/z_image", "main", "split_files/text_encoders/qwen_3_4b.safetensors", "qwen_3_4b.safetensors"));
        file.ResolveUrl.Should().Be("https://huggingface.co/Comfy-Org/z_image/resolve/main/split_files/text_encoders/qwen_3_4b.safetensors");
        file.PageUrl.Should().Be("https://huggingface.co/Comfy-Org/z_image");
    }

    [Fact]
    public void Parse_AFileAtTheTop_AndAnEncodedName()
    {
        var file = HuggingFaceLink.Parse("https://huggingface.co/owner/repo/resolve/v1.0/my%20model%20v2.safetensors")!;

        file.Should().Be(new HuggingFaceFile("owner/repo", "v1.0", "my model v2.safetensors", "my model v2.safetensors"));
        file.ResolveUrl.Should().Be("https://huggingface.co/owner/repo/resolve/v1.0/my%20model%20v2.safetensors", "each part escaped again");
    }

    [Theory]
    [InlineData("https://huggingface.co/black-forest-labs/FLUX.1-dev")]
    [InlineData("https://huggingface.co/black-forest-labs/FLUX.1-dev/")]
    [InlineData("https://huggingface.co/black-forest-labs/FLUX.1-dev/tree/main")]
    [InlineData("https://huggingface.co/black-forest-labs/FLUX.1-dev/tree/main/vae")]
    [InlineData("https://huggingface.co/black-forest-labs/FLUX.1-dev/blob/main")]
    [InlineData("https://huggingface.co/black-forest-labs/FLUX.1-dev/blob/main/vae/")]
    [InlineData("https://huggingface.co/")]
    [InlineData("huggingface.co")]
    public void KindOf_ALinkThatNamesNoFile_IsARepository(string link)
    {
        HuggingFaceLink.KindOf(link).Should().Be(HuggingFaceLinkKind.Repository);
        HuggingFaceLink.Parse(link).Should().BeNull();
    }

    [Theory]
    [InlineData("https://civitai.com/models/2833924")]
    [InlineData("https://example.com/owner/repo/resolve/main/a.safetensors")]
    [InlineData("https://huggingface.co.evil.example/owner/repo/resolve/main/a.safetensors")]
    [InlineData("https://user@huggingface.co/owner/repo/resolve/main/a.safetensors")]
    [InlineData("https://notreallyhuggingface.co/owner/repo/resolve/main/a.safetensors")]
    [InlineData("ftp://huggingface.co/owner/repo/resolve/main/a.safetensors")]
    [InlineData("flux vae")]
    [InlineData("")]
    [InlineData(null)]
    public void KindOf_AnotherSite_OrNoLink_IsNone(string? text)
    {
        HuggingFaceLink.KindOf(text).Should().Be(HuggingFaceLinkKind.None);
        HuggingFaceLink.Parse(text).Should().BeNull();
    }

    [Theory]
    // Review Focus 5: a path that climbs out, or a slash hidden in an escape, is never a file.
    [InlineData("https://huggingface.co/owner/repo/resolve/main/../../../Windows/evil.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/vae/../a.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/%2e%2e/a.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/./a.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/a%2F..%2F..%2Fb.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/a%5C..%5Cb.safetensors")]
    [InlineData("https://huggingface.co/../repo/resolve/main/a.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/../a.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main//a.safetensors")]
    public void Parse_DotDotOrAHiddenSlash_IsNotAFile(string link)
    {
        HuggingFaceLink.Parse(link).Should().BeNull();
        HuggingFaceLink.KindOf(link).Should().Be(HuggingFaceLinkKind.Repository);
    }

    [Theory]
    // Review Focus 5: only a safe file name is used.
    [InlineData("https://huggingface.co/owner/repo/resolve/main/CON.safetensors", "_CON.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/nul", "_nul")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/C%3A%7Cwin.safetensors", "C__win.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/main/model.safetensors.", "model.safetensors")]
    public void Parse_AReservedOrUnsafeName_IsMadeSafe(string link, string fileName)
    {
        HuggingFaceLink.Parse(link)!.FileName.Should().Be(fileName);
    }

    // ---- Review round 1 of #46 (S11): links that name a file in another way ----

    [Theory]
    [InlineData("https://hf.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    [InlineData("hf.co/Comfy-Org/z_image/resolve/main/split_files/text_encoders/qwen_3_4b.safetensors?download=true")]
    [InlineData("https://HF.CO/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors")]
    public void Parse_AnHfCoLink_IsAFile_AskedOfHuggingFaceCo(string link)
    {
        HuggingFaceLink.KindOf(link).Should().Be(HuggingFaceLinkKind.File);

        var file = HuggingFaceLink.Parse(link)!;

        file.Should().Be(new HuggingFaceFile("Comfy-Org/z_image", "main", "split_files/text_encoders/qwen_3_4b.safetensors", "qwen_3_4b.safetensors"));
        new Uri(file.ResolveUrl).Host.Should().Be("huggingface.co");
        new Uri(file.PageUrl).Host.Should().Be("huggingface.co");
    }

    [Theory]
    [InlineData("https://huggingface.co/owner/repo/blob/refs%2Fpr%2F3/vae/ae.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/resolve/refs%2fpr%2f3/vae/ae.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/blob/refs/pr/3/vae/ae.safetensors")]
    public void Parse_APullRequestRevision_IsARevision_KeptEncoded(string link)
    {
        var file = HuggingFaceLink.Parse(link)!;

        file.Should().Be(new HuggingFaceFile("owner/repo", "refs/pr/3", "vae/ae.safetensors", "ae.safetensors"));
        file.ResolveUrl.Should().Be("https://huggingface.co/owner/repo/resolve/refs%2Fpr%2F3/vae/ae.safetensors");
    }

    [Theory]
    [InlineData("https://huggingface.co/owner/repo/blob/refs/pr/3")]
    [InlineData("https://huggingface.co/owner/repo/blob/refs/pr/x/a.safetensors")]
    [InlineData("https://huggingface.co/owner/repo/blob/refs%2Fheads%2Fmain/a.safetensors")]
    public void Parse_OtherRefs_AreNoFile(string link) => HuggingFaceLink.Parse(link).Should().BeNull();

    [Theory]
    [InlineData("https://huggingface.co/datasets/owner/repo/resolve/main/data.parquet")]
    [InlineData("https://huggingface.co/datasets/owner/repo")]
    [InlineData("https://huggingface.co/spaces/owner/app/blob/main/app.py")]
    [InlineData("hf.co/spaces/owner/app")]
    public void KindOf_ADatasetOrASpace_IsOther(string link)
    {
        HuggingFaceLink.KindOf(link).Should().Be(HuggingFaceLinkKind.Other);
        HuggingFaceLink.Parse(link).Should().BeNull();
        HuggingFaceLink.OtherText.Should().Be("This link is to a dataset or a space. Studio downloads model files.");
    }
}
