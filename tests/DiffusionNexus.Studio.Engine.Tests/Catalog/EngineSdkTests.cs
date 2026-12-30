using System.IO.Compression;
using System.Text.Json;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine.Tests.Catalog;

public sealed class EngineSdkTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakePrograms _programs = new();
    private readonly TestLog _log = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>The catalog checkout of the tests: Studio's entry and what it names, as they are in the catalog's repo.</summary>
    internal static string Checkout => Path.Combine(AppContext.BaseDirectory, "TestData", "Catalog");

    private EngineSdk Sdk(string? checkout, byte[]? archive = null, string? manifest = null) =>
        new(_programs, _folder.At("catalog"), checkout, () => new MemoryStream(archive ?? []), () => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(manifest ?? "{}")),
            _log.For<EngineSdk>());

    // As dn-catalog packs one.
    private static (byte[] Archive, string Manifest) Pack(string checkout, int version, string commit)
    {
        var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.EnumerateFiles(checkout, "*", SearchOption.AllDirectories))
                zip.CreateEntryFromFile(file, Path.GetRelativePath(checkout, file).Replace('\\', '/'));
        }

        var bytes = memory.ToArray();
        var manifest = JsonSerializer.Serialize(new
        {
            schemaVersion = 1, catalogVersion = version, channel = "Stable", commit, generatedAt = "2026-12-27T10:00:00+00:00",
            archive = new { name = "catalog.zip", sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(), bytes = bytes.Length },
            workloads = Array.Empty<object>(), workflows = Array.Empty<object>(),
        });
        return (bytes, manifest);
    }

    [Fact]
    public async Task The_entry_says_what_belongs_into_the_engine()
    {
        using var sdk = Sdk(Checkout);

        var entry = await sdk.EntryAsync(default);

        entry.Should().NotBeNull();
        var configuration = entry!.Configuration;
        configuration.Id.Should().Be(EngineSdk.EntryId);
        configuration.Repository.RepositoryUrl.Should().Be("https://github.com/comfyanonymous/ComfyUI");
        configuration.Repository.CommitHash.Should().BeNullOrEmpty();
        configuration.Python.PythonVersion.Should().Be("3.12");
        configuration.GitRepositories.Should().ContainSingle().Which.Url.Should().Be("https://github.com/KLL535/ComfyUI_Simple_Qwen3-VL-gguf");
        entry.WheelUrl.Should().StartWith("https://github.com/JamePeng/").And.Contain("cu130").And.EndWith("win_amd64.whl");
        entry.WheelName.Should().Be("JamePeng cu130");

        entry.Sizes.Select(s => (s.CardGigabytes, FileOf(s.Model), FileOf(s.Projector))).Should().Equal(
            (8, "Q4_K_M", "mmproj-Q8_0"), (12, "Q5_K_M", "mmproj-f16"), (16, "Q6_K", "mmproj-f16"), (24, "Q8_0", "mmproj-f16"), (32, "Q8_0", "mmproj-f16"));

        static string FileOf(Uri link) => link.Segments[^1].Replace("Qwen3-VL-8B-Abliterated-Caption-it.", "").Replace(".gguf", "");
    }

    /// <summary>An SDK skips an entry whose target it does not know. The catalogs up to v11 name the older app, the ones after it Studio (#121).</summary>
    [Theory]
    [InlineData("Studio")]
    [InlineData("DiffusionNexusCore")]
    public async Task The_entry_is_found_whichever_app_the_catalog_names(string target)
    {
        var copy = _folder.Folder("catalog-of-" + target);
        foreach (var file in Directory.EnumerateFiles(Checkout, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(copy, Path.GetRelativePath(Checkout, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        var entryFile = Path.Combine(copy, "workloads", "engine-captions", "workload.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(entryFile))!;
        json["workloadTarget"] = target;
        File.WriteAllText(entryFile, json.ToJsonString());
        using var sdk = Sdk(copy);

        (await sdk.EntryAsync(default)).Should().NotBeNull();
    }

    /// <summary>
    /// The table "Which cards" of the design was looked up for this CUDA version and this PyTorch. When the entry changes, look at it again: which
    /// cards the new packages hold code for, and which driver NVIDIA asks for. Then change <see cref="CardVerdict"/>.
    /// </summary>
    [Fact]
    public async Task Which_cards_fit_was_looked_up_for_the_CUDA_version_of_the_entry()
    {
        using var sdk = Sdk(Checkout);

        var torch = (await sdk.EntryAsync(default))!.Configuration.Torch;

        torch.CudaVersion.Should().Be(CardVerdict.Cuda);
        torch.TorchVersion.Should().Be("2.11.0");
    }

    // The other tests bring a catalog of their own, so they stay green when the one in the build has no engine (#126).
    [Fact]
    public async Task The_catalog_in_this_build_has_the_engine()
    {
        using var sdk = new EngineSdk(_programs, _folder.At("catalog"), null, EngineSdk.Seed("catalog.zip"), EngineSdk.Seed("manifest.json"), _log.For<EngineSdk>());

        var entry = await sdk.EntryAsync(default);

        entry.Should().NotBeNull();
        entry!.Configuration.Torch.CudaVersion.Should().Be(CardVerdict.Cuda, "the cards that fit were looked up for this version");
        entry.Sizes.Should().NotBeEmpty();
        entry.WheelUrl.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_catalog_without_the_entry_says_so()
    {
        var other = _folder.Folder("other");
        File.Copy(Path.Combine(Checkout, "catalog.json"), Path.Combine(other, "catalog.json"));
        File.WriteAllText(Path.Combine(other, "repositories.json"), "[]");
        File.WriteAllText(Path.Combine(other, "wheels.json"), "[]");
        using var sdk = Sdk(other);

        (await sdk.EntryAsync(default)).Should().BeNull();
        _log.Line("This Studio brought no engine along*").Level.Should().Be(Studio.Core.Logging.LineLevel.Warning);
    }

    [Fact]
    public async Task The_catalog_Studio_brings_along_lies_in_a_folder_named_after_it()
    {
        var (archive, manifest) = Pack(Checkout, 11, "0123456789abcdef0123456789abcdef01234567");
        using var sdk = Sdk(null, archive, manifest);

        var entry = await sdk.EntryAsync(default);

        entry!.CatalogVersion.Should().Be(11);
        entry.CatalogCommit.Should().Be("0123456789abcdef0123456789abcdef01234567");
        Directory.Exists(_folder.At("catalog", "v11-0123456789ab")).Should().BeTrue();
    }

    [Fact]
    public async Task An_older_Studio_brings_its_own_catalog_back_and_only_folders_of_catalogs_are_deleted()
    {
        // A newer Studio was here; then the user went back to this one.
        _folder.File(@"catalog\v12-fedcba987654\catalog.json");
        _folder.File(@"catalog\v9-aaaaaaaaaaaa\catalog.json");
        var mine = _folder.File(@"catalog\vacation\picture.png");
        var file = _folder.File(@"catalog\v10-notes.txt");
        var (archive, manifest) = Pack(Checkout, 11, "0123456789abcdef0123456789abcdef01234567");
        using var sdk = Sdk(null, archive, manifest);

        (await sdk.EntryAsync(default))!.CatalogVersion.Should().Be(11);

        Directory.GetDirectories(_folder.At("catalog")).Select(Path.GetFileName).Should().BeEquivalentTo("v11-0123456789ab", "vacation");
        File.Exists(mine).Should().BeTrue();
        File.Exists(file).Should().BeTrue();
    }

    [Fact]
    public void Nothing_is_read_or_written_before_the_first_question()
    {
        using var sdk = new EngineSdk(_programs, _folder.At("catalog"), null, () => throw new InvalidOperationException(), () => throw new InvalidOperationException());

        Directory.Exists(_folder.At("catalog")).Should().BeFalse();
        _programs.Runs.Should().BeEmpty();
    }

    [Fact]
    public async Task The_catalog_in_this_build_can_be_read()
    {
        // The real one: whatever it holds, Studio must be able to open it. It gets the entry with the catalog's next release.
        using var sdk = new EngineSdk(_programs, _folder.At("catalog"), null, EngineSdk.Seed("catalog.zip"), EngineSdk.Seed("manifest.json"), _log.For<EngineSdk>());

        var entry = await sdk.EntryAsync(default);

        if (entry is null) _log.Line("This Studio brought no engine along*");
        else entry.Configuration.Torch.CudaVersion.Should().Be(CardVerdict.Cuda, "look at 'Which cards' in the design");
        Directory.GetDirectories(_folder.At("catalog"), "v*").Should().ContainSingle();
    }

    [Fact]
    public async Task The_engines_line_in_the_users_Git_settings_is_taken_out_and_no_other()
    {
        var comfy = _folder.At("Engine", "ComfyUI");
        var written = comfy.Replace('\\', '/');
        _programs.Answer = run => FakePrograms.Says(run.Arguments.Contains("--get-all") ? $"D:/Mine\0{written}\0{comfy}\0*\0" : "");
        using var sdk = Sdk(Checkout);

        await sdk.ForgetSafeDirectoryAsync(comfy, default);

        _programs.Runs.Should().OnlyContain(r => r.FileName == "git");
        _programs.Runs.Skip(1).Select(r => r.Arguments).Should().Equal(
            $"config --global --fixed-value --unset-all safe.directory \"{written}\"", $"config --global --fixed-value --unset-all safe.directory \"{comfy}\"");
    }

    [Fact]
    public async Task No_Git_and_no_line_are_nothing_to_do()
    {
        using var sdk = Sdk(Checkout);
        await sdk.ForgetSafeDirectoryAsync(_folder.At("ComfyUI"), default);

        _programs.Answer = _ => FakePrograms.Says("", 1);
        await sdk.ForgetSafeDirectoryAsync(_folder.At("ComfyUI"), default);

        _programs.Runs.Should().HaveCount(2);
        _log.Log.Lines.Should().NotContain(l => l.Level >= Studio.Core.Logging.LineLevel.Warning);
    }
}
