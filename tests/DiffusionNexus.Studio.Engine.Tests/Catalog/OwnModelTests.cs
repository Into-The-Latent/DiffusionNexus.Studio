using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Catalog;

/// <summary>What the user's own model files say of themselves (#144). They may be anything: whatever was chosen in a file dialog.</summary>
public sealed class OwnModelTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly TestLog _log = new();

    public void Dispose() => _folder.Dispose();

    private string Write(string name, byte[] bytes)
    {
        File.WriteAllBytes(_folder.At(name), bytes);
        return _folder.At(name);
    }

    // ---------- the header ----------

    [Theory]
    [InlineData(2), InlineData(3)]
    public void The_architecture_is_found_wherever_it_stands(uint version)
    {
        var file = Write("a.gguf", Gguf.File(version,
            ("tokens", new[] { "one", "two", "" }), ("numbers", new object[] { 1, 2, 3 }), ("flag", true), ("wide", 1.5), ("general.architecture", "qwen35")));

        GgufFile.Read(file).Should().Be(new GgufFile("qwen35", false, new FileInfo(file).Length));
    }

    [Fact]
    public void The_part_that_sees_is_known_by_either_of_its_marks()
    {
        GgufFile.Read(Write("a.gguf", Gguf.File(3, ("general.architecture", "clip")))).IsProjector.Should().BeTrue();
        GgufFile.Read(Write("b.gguf", Gguf.File(3, ("general.architecture", "new-eyes"), ("general.type", "mmproj")))).IsProjector.Should().BeTrue();
        GgufFile.Read(Write("c.gguf", Gguf.Model())).IsProjector.Should().BeFalse();
    }

    [Theory]
    [InlineData(""), InlineData("GG"), InlineData("PK\u0003\u0004 a zip file that is long enough"), InlineData("GGUF")]
    public void Another_file_is_none(string text) =>
        FluentActions.Invoking(() => GgufFile.Read(Write("a.gguf", System.Text.Encoding.ASCII.GetBytes(text)))).Should().Throw<InvalidDataException>();

    // The oldest form counts with shorter numbers, and nothing makes it any more.
    [Theory]
    [InlineData(0), InlineData(1), InlineData(0x03000000)]
    public void A_version_nobody_knows_is_none(uint version) =>
        FluentActions.Invoking(() => GgufFile.Read(Write("a.gguf", Gguf.File(version, ("general.architecture", "x"))))).Should().Throw<InvalidDataException>();

    [Fact]
    public void A_header_that_breaks_off_anywhere_says_nothing_and_throws_nothing_else()
    {
        var whole = Gguf.File(3, ("tokens", new[] { "one", "two" }), ("general.architecture", "qwen3vl"));
        for (var length = 24; length < whole.Length; length++) GgufFile.Read(Write("a.gguf", whole[..length])).Architecture.Should().BeNull($"{length} bytes");
    }

    // Lengths that ask for all memory there is, or lead back in front of the file.
    [Theory]
    [InlineData(ulong.MaxValue), InlineData(long.MaxValue), InlineData(1UL << 40), InlineData(ulong.MaxValue / 4 + 1)]
    public void A_wrong_length_costs_nothing(ulong length)
    {
        var text = Gguf.File(3, ("general.architecture", "qwen3vl"));
        BitConverter.GetBytes(length).CopyTo(text, 24);
        var array = Gguf.File(3, ("numbers", new object[] { 1, 2 }), ("general.architecture", "qwen3vl"));
        BitConverter.GetBytes(length).CopyTo(array, 24 + 8 + "numbers".Length + 8);
        var values = Gguf.File(3);
        BitConverter.GetBytes(length).CopyTo(values, 16);

        foreach (var bytes in new[] { text, array, values }) GgufFile.Read(Write("a.gguf", bytes)).Architecture.Should().BeNull();
    }

    // ---------- the kind ----------

    [Theory]
    [InlineData("qwen3vl", "qwen3"), InlineData("qwen3vlmoe", "qwen3"), InlineData("QWEN3-VL", "qwen3"), InlineData("qwen35", "qwen35"), InlineData("qwen35moe", "qwen35")]
    [InlineData("qwen3_5", "qwen35"), InlineData("qwen4", "qwen4"), InlineData("qwen4vl", "qwen4"), InlineData("qwen2vl", "generic"), InlineData("gemma4", "generic"), InlineData("qwen3", "generic")]
    public void The_file_says_how_the_engine_talks_to_it(string architecture, string handler) => ModelKind.Of(architecture).Should().Be(handler);

    [Fact]
    public void Every_kind_has_its_name_and_an_unknown_one_its_own()
    {
        ModelKind.All.Select(k => ModelKind.NameOf(k.Handler)).Should().Equal("Qwen3-VL", "Qwen3.5", "Qwen4", "Let the file say");
        ModelKind.NameOf("later").Should().Be("later");
    }

    // ---------- the pair ----------

    [Fact]
    public void A_good_pair_comes_with_its_kind_and_size()
    {
        var (model, projector) = (Write("Big Model.Q8.gguf", Gguf.Model("qwen35")), Write("mmproj.gguf", Gguf.Projector()));

        var look = OwnModel.Look(model, projector, _log.For<OwnModel>());

        look.Problem.Should().BeNull();
        look.Files.Should().Be(new ModelFiles(model, projector) { Handler = "qwen35" });
        look.Files!.Name.Should().Be("Big Model.Q8");
        look.Bytes.Should().Be(new FileInfo(model).Length + new FileInfo(projector).Length);
    }

    [Fact]
    public void A_pair_the_wrong_way_round_is_put_right()
    {
        var (model, projector) = (Write("a.gguf", Gguf.Model()), Write("b.gguf", Gguf.Projector()));

        OwnModel.Look(projector, model, _log.For<OwnModel>()).Files.Should().Be(new ModelFiles(model, projector));
    }

    [Fact]
    public void What_cannot_be_used_is_said_in_a_sentence()
    {
        var (model, projector, zip, cut) = (Write("a.gguf", Gguf.Model()), Write("b.gguf", Gguf.Projector()), Write("c.zip", new byte[100]), Write("d.gguf", Gguf.Model()[..30]));

        Problem(model, _folder.At("gone.gguf")).Should().Be("gone.gguf is not there.");
        Problem(zip, projector).Should().Be("c.zip is not a GGUF file, and the engine reads no others.");
        Problem(cut, projector).Should().Be("d.gguf is damaged, or its download is not finished.");
        Problem(model, model.ToUpperInvariant()).Should().Be("Both are the same file. The second one is the part that sees; its name mostly begins with \"mmproj\".");
        Problem(projector, Write("e.gguf", Gguf.Projector())).Should().Be("Both files are the part that sees. The model itself is missing.");
        Problem(model, Write("f.gguf", Gguf.Model())).Should().Be("Neither file is the part that sees. It comes with the model, and its name mostly begins with \"mmproj\".");
        using (new FileStream(model, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Problem(model, projector).Should().Be("a.gguf cannot be read right now. The Console says why.");
        }

        _log.NoMessageHolds("a.gguf");

        string? Problem(string first, string second)
        {
            var look = OwnModel.Look(first, second, _log.For<OwnModel>());
            look.Files.Should().BeNull();
            return look.Problem;
        }
    }
}
