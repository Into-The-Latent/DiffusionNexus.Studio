using System.Text.Json.Nodes;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.Installation;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Programs;
using DiffusionNexus.Studio.Engine.Tests.Catalog;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Programs;

/// <summary>The real SDK as far as it can be asked without installing anything (#190).</summary>
public sealed class ProgramSdkTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakePrograms _programs = new();

    public void Dispose() => _folder.Dispose();

    private EngineSdk Seed() => new(_programs, _folder.At("catalog"), null, EngineSdk.Seed("catalog.zip"), EngineSdk.Seed("manifest.json"));

    // The sizes and the texts of ProgramKind were written for these. When the catalog gets another one, look at them again.
    [Fact]
    public async Task The_catalog_in_this_build_has_the_six_programs()
    {
        using var sdk = Seed();

        var programs = await sdk.ProgramsAsync(default);

        programs.Select(p => p.Kind.Kind).Should().Equal(
            InstallationKind.AiToolkit, InstallationKind.ComfyUi, InstallationKind.Forge, InstallationKind.Automatic1111, InstallationKind.Fooocus, InstallationKind.AceStep);
        programs[1].Configuration.Id.Should().Be(new Guid("1f0a3aef-15d9-4b8a-80dc-b03f318e414f"), "the plain ComfyUI with its Manager");
        programs.Should().OnlyContain(p => p.Catalog.StartsWith("catalog v") && p.Configuration.Repository.RepositoryUrl.StartsWith("https://github.com/"));
        programs.Single(p => p.Kind.NeedsOwnPython).Configuration.Python.PythonVersion.Should().Be("3.10");
    }

    // What the SDK will call the folder it makes: a wrong name here would delete or start nothing, and would show the wrong place.
    [Fact]
    public async Task The_folder_in_it_has_the_repositorys_name()
    {
        using var sdk = Seed();

        foreach (var program in (await sdk.ProgramsAsync(default)).Where(p => p.Kind.Kind != InstallationKind.AiToolkit))
            program.Configuration.Repository.RepositoryUrl.TrimEnd('/').Should().EndWith($"/{program.Kind.Repository}");
    }

    [Theory]
    [InlineData("isReleaseConfig", "false")]
    [InlineData("isLegacy", "true")]
    [InlineData("workloadTarget", "\"Studio\"")]
    public async Task What_is_not_released_or_meant_for_another_app_is_no_program(string field, string value)
    {
        (await ProgramsOf(_ => { })).Should().ContainSingle();
        (await ProgramsOf(json => json[field] = JsonNode.Parse(value))).Should().BeEmpty();
    }

    [Fact]
    public async Task An_entry_with_models_is_a_workload_and_no_program() =>
        (await ProgramsOf(json => json["modelDownloads"] = Entry()["modelDownloads"]!.DeepClone())).Should().BeEmpty();

    private static JsonNode Entry() => JsonNode.Parse(File.ReadAllText(Path.Combine(EngineSdkTests.Checkout, "workloads", "engine-captions", "workload.json")))!;

    // The engine's entry of the tests' catalog, made into one of a program.
    private async Task<IReadOnlyList<ProgramEntry>> ProgramsOf(Action<JsonNode> change)
    {
        var copy = _folder.Folder($"of-{Guid.NewGuid():N}"[..12]);
        foreach (var file in new[] { "catalog.json", "repositories.json", "wheels.json" }) File.Copy(Path.Combine(EngineSdkTests.Checkout, file), Path.Combine(copy, file));

        var json = Entry();
        json["workloadTarget"] = "Installer";
        (json["isReleaseConfig"], json["isLegacy"]) = (true, false);
        (json["modelDownloads"], json["workflows"]) = (new JsonArray(), new JsonArray());
        change(json);
        Directory.CreateDirectory(Path.Combine(copy, "workloads", "engine-captions"));
        File.WriteAllText(Path.Combine(copy, "workloads", "engine-captions", "workload.json"), json.ToJsonString());

        using var sdk = new EngineSdk(_programs, _folder.At("catalog"), copy, () => Stream.Null, () => new MemoryStream("{}"u8.ToArray()));
        return await sdk.ProgramsAsync(default);
    }

    // ---------- the page of AI-Toolkit: a step of Studio's own in place of the SDK's ----------

    private InstallationContext Toolkit(List<string> lines)
    {
        _folder.File(@"home\AI-Toolkit\ui\package.json");
        return new InstallationContext
        {
            Configuration = new() { Repository = new() { Type = Installer.SDK.Models.Configuration.RepositoryType.AIToolkit, RepositoryUrl = "https://github.com/ostris/ai-toolkit" } },
            TargetDirectory = _folder.At("home"), Options = InstallationOptions.Default, RepositoryPath = _folder.At("home", "AI-Toolkit"), LogProgress = new Lines(lines)
        };
    }

    private sealed class Lines(List<string> to) : IProgress<InstallLogEntry>
    {
        public void Report(InstallLogEntry value) => to.Add(value.Message);
    }

    [Fact]
    public void The_SDK_takes_Studios_step_for_the_page()
    {
        using var sdk = Seed();
        sdk.HandlerOf(InstallationStep.BuildAIToolkitUI).Should().BeOfType<NpmInstallStep>("the SDK's own starts npm past Studio, which could then not end it");
    }

    [Fact]
    public async Task The_page_is_fetched_by_a_program_Studio_can_end()
    {
        var npm = _folder.File(@"node\npm.cmd");
        _programs.Answer = _ => FakePrograms.Says("added 700 packages");

        var result = await new NpmInstallStep(_programs, () => npm).ExecuteAsync(Toolkit([]), default);

        result.IsSuccess.Should().BeTrue();
        var run = _programs.Runs.Should().ContainSingle().Which;
        (run.FileName, run.Arguments, run.WorkingDirectory).Should().Be((npm, "install", _folder.At("home", "AI-Toolkit", "ui")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task Without_its_parts_the_page_is_a_warning(int hasNpm)
    {
        var npm = _folder.File(@"node\npm.cmd");
        _programs.Answer = _ => FakePrograms.Says("ECONNRESET", exitCode: 1);

        var result = await new NpmInstallStep(_programs, () => hasNpm == 1 ? npm : null).ExecuteAsync(Toolkit([]), default);

        (result.IsSuccess, result.ShouldContinue).Should().Be((false, true), "AI-Toolkit fetches them itself when it is started");
    }

    [Fact]
    public async Task A_stop_while_the_page_is_fetched_is_a_stop()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var run = () => new NpmInstallStep(_programs, () => _folder.File(@"node\npm.cmd")).ExecuteAsync(Toolkit([]), stop.Token);
        await run.Should().ThrowAsync<OperationCanceledException>();
    }

    // A setup program writes the new folders into Windows' settings, and a program that runs already never sees them.
    [Theory]
    [InlineData(@"C:\a;C:\b", @"C:\b;C:\node", @"D:\own", @"C:\a;C:\b;C:\node;D:\own")]
    [InlineData(@"C:\a\;c:\B", @"C:\A;C:\b\", null, @"C:\a\;c:\B")]
    [InlineData("", "", "", "")]
    [InlineData(null, @"C:\x;;", null, @"C:\x")]
    public void New_folders_are_taken_into_the_search_path(string? mine, string? machine, string? user, string expected) => FreshPath.Merge(mine, machine, user).Should().Be(expected);
}
