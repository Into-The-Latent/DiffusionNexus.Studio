using DiffusionNexus.Studio.Core.Installations.Updating;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations.Updating;

/// <summary>The Python packages of an installation (#169): every rule was learnt by the old app on real ones. Its code has nothing new here.</summary>
public sealed class PythonPackagesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dnx-packages-").FullName;
    private readonly string _folder;
    private readonly StandInTools _tools = new() { HasNoNews = true };

    public PythonPackagesTests()
    {
        _folder = Path.Combine(_root, "here");
        foreach (var (file, text) in new[] { (@".git\HEAD", "1111111111111111111111111111111111111111"), (@"toolkit\x", ""), ("run.py", ""), ("requirements.txt", "torch\n") }) MadeRepository.Write(_folder, file, text);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<UpdateFinding?> Look() => ToolkitUpdate.LookAsync(_folder, _tools, isFetched: false, CancellationToken.None);

    private Task<string> Update() => ToolkitUpdate.UpdateAsync(_folder, _tools, CancellationToken.None);

    private string Environment(string name = "venv", bool hasUv = false)
    {
        MadeRepository.Write(_folder, $@"{name}\Scripts\python.exe", "");
        if (hasUv) MadeRepository.Write(_folder, $@"{name}\Scripts\uv.exe", "");
        return Path.Combine(_folder, name);
    }

    // What the old app has left unfinished is understood, and the other way round.
    [Fact]
    public async Task TheOldAppsMark_IsUnderstood()
    {
        File.WriteAllText(Path.Combine(Environment(), "diffusion-nexus-packages-pending.txt"), "");
        (await Look())!.Summary.Should().Be("Its Python packages are not all in yet.");
    }

    [Fact]
    public async Task PackagesThatDoNotFitTogether_AreSaid_AndNotOfferedAgain()
    {
        Environment();
        _tools.Answers = (_, a) => a.EndsWith("pip check", StringComparison.Ordinal) ? new ToolAnswer(1, "Checked 200 packages\na 1.0 requires b, which is not installed.\n", "") : null;
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("The code and the packages are new, but the packages do not fit together, so a training may not start. The console names them.");
        _tools.Told.Should().Contain("a 1.0 requires b, which is not installed.");
        (await Look()).Should().BeNull("another update would find the same");
    }

    [Theory]
    [InlineData("git+https://example.com/diffusers.git@c943837", "c943837", "kernels")]
    [InlineData("git+https://example.com/diffusers.git@c943837", "8600b4c", "diffusers kernels")]
    [InlineData("#git+https://example.com/diffusers.git@c943837", "c943837", "diffusers kernels")]
    [InlineData("diffusers==0.36.0", null, "diffusers kernels")]
    public async Task ThePackageFromGit_IsTakenOutOnlyWhenAnotherOneIsAskedFor(string asked, string? installed, string gone)
    {
        Environment();
        MadeRepository.Write(_folder, "requirements_base.txt", $"safetensors\n{asked}\n");
        var info = Info("diffusers-0.36.0");
        if (installed is not null) File.WriteAllText(Path.Combine(info, "direct_url.json"), "{\"vcs_info\":{\"commit_id\":\"" + installed + "\"}}");
        await Update();
        _tools.Packages.Should().ContainSingle(p => p.Contains("uninstall")).Which.Should().Be($"python -u -m pip uninstall -y {gone}");
    }

    [Fact]
    public async Task ItsOwnUv_IsUsedBeforePip()
    {
        Environment(hasUv: true);
        await Update();
        _tools.Packages.Where(p => !p.Contains("sysconfig")).Should().Equal("uv pip uninstall kernels", $"uv pip install -r {Path.Combine(_folder, "requirements.txt")}", "uv pip check");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEnvironmentWithoutPip_IsDoneWithTheUvOfThePc_IfThereIsOne(bool hasUv)
    {
        Environment();
        _tools.Answers = (p, a) => a == "-m pip --version" ? StandInTools.Bad("No module named pip") : p == "uv" && hasUv ? new ToolAnswer(0, "", "") : null;
        if (hasUv)
        {
            await Update();
            _tools.Packages.Should().Contain("uv pip check");
        }
        else (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("Neither pip nor uv was found for its Python, so its packages could not be updated with the code. Nothing was changed.");
    }

    [Fact]
    public async Task WithoutAnEnvironment_NothingIsChanged_AndThatIsSaid()
    {
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("There is no Python environment (.venv or venv) in its folder, so its packages could not be updated with the code. Nothing was changed.");
        (await Look()).Should().BeNull();
    }

    [Fact]
    public async Task OfTwoEnvironments_TheOneTheToolkitUsesItself_IsUpdated()
    {
        Environment();
        var own = Environment(".venv");
        await Update();
        _tools.Calls.Where(c => c.Program != "git").Should().OnlyContain(c => c.Variables["VIRTUAL_ENV"] == own && c.Variables["UV_PYTHON"] == Path.Combine(own, "Scripts", "python.exe") && c.Variables["PIP_USER"] == "0" && c.Variables["PYTHONHOME"] == null);
    }

    // ---------- packages an update has left half deleted ----------

    private string Info(string nameAndVersion, bool isWhole = true)
    {
        var info = Directory.CreateDirectory(Path.Combine(_folder, "venv", "Lib", "site-packages", $"{nameAndVersion}.dist-info")).FullName;
        File.WriteAllText(Path.Combine(info, "METADATA"), "");
        if (isWhole) File.WriteAllText(Path.Combine(info, "RECORD"), "");
        return info;
    }

    private string Code(string package)
    {
        MadeRepository.Write(_folder, $@"venv\Lib\site-packages\{package}\__init__.py", "");
        return Path.Combine(_folder, "venv", "Lib", "site-packages", package);
    }

    // What uv and pip do: the package is whole again.
    private ToolAnswer? Repairing(string program, string arguments)
    {
        if (arguments.Contains("--no-deps")) Info(arguments[(arguments.LastIndexOf(' ') + 1)..].Replace("==", "-"));
        return null;
    }

    [Theory]
    [InlineData("tqdm-4.60.0", "tqdm-4.67.3")]
    [InlineData("Huggingface.Hub-0.36.2", "huggingface_hub-1.23.0")]
    public async Task AnOldInfoBesideAWholeOne_Goes(string old, string whole)
    {
        Environment(hasUv: true);
        var (oldInfo, wholeInfo) = (Info(old, isWhole: false), Info(whole));
        await Update();
        (Directory.Exists(oldInfo), Directory.Exists(wholeInfo)).Should().Be((false, true));
        Directory.GetFileSystemEntries(Path.Combine(_folder, "venv")).Select(Path.GetFileName).Should().BeEquivalentTo("Lib", "Scripts");
    }

    [Fact]
    public async Task AHalfDeletedPackageTheRequirementsBringBack_GoesBeforeThem()
    {
        Environment(hasUv: true);
        var (info, code) = (Info("torch-2.8.0", isWhole: false), Code("torch"));
        bool? isThere = null;
        _tools.Answers = (_, a) =>
        {
            if (a.Contains(" -r ")) isThere = Directory.Exists(info) || Directory.Exists(code);
            return null;
        };
        await Update();
        isThere.Should().BeFalse();
    }

    [Fact]
    public async Task OneThatIsHeld_StaysWhole_AndIsNamed()
    {
        Environment(hasUv: true);
        var (info, code) = (Info("torch-2.8.0", isWhole: false), Code("torch"));
        using (File.Open(Path.Combine(info, "METADATA"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("Some of its Python packages are half deleted and could not be repaired. Close everything that uses it, then update it again.");
        }

        (Directory.Exists(code), File.Exists(Path.Combine(info, "METADATA"))).Should().Be((true, true));
        _tools.Told.Should().Contain("Half deleted: torch 2.8.0");
        (await Look())!.Summary.Should().Be("Its Python packages are not all in yet.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneNobodyBringsBack_IsPutBackInItsVersion_BeforeTheRequirements(bool hasUv)
    {
        Environment(hasUv: hasUv);
        Info("some_other-1.0", isWhole: false);
        Info("torch-2.8.0+cu128", isWhole: false);
        _tools.Answers = Repairing;
        await Update();
        var install = hasUv ? "uv pip install --no-deps --reinstall-package {0} " : "python -u -m pip install --progress-bar off --no-deps --ignore-installed ";
        _tools.Packages.Where(p => p.Contains("--no-deps")).Should().Equal(
            string.Format(install, "some_other") + "some_other==1.0", string.Format(install, "torch") + "--index-url https://download.pytorch.org/whl/cu128 torch==2.8.0+cu128");
        _tools.Packages.ToList().FindLastIndex(p => p.Contains("--no-deps")).Should().BeLessThan(_tools.Packages.ToList().FindIndex(p => p.Contains(" -r ")));
    }

    [Theory]
    [InlineData("<0.13,>=0.12.0", "0.13.0", true)]
    [InlineData("<0.13,>=0.12.0", "0.12.9", false)]
    [InlineData("<=0.13", "0.13.0", false)]
    [InlineData("<0.13", null, false)]
    public async Task ALeftoverOfAnOlderUpdate_CountsAsOne(string bound, string? installed, bool isOne)
    {
        Environment();
        File.WriteAllText(Path.Combine(Info("transformers-5.5.3"), "METADATA"), $"Name: transformers\nRequires-Dist: kernels{bound}; extra == \"kernels\"\n");
        if (installed is not null) Info($"kernels-{installed}");
        ((await Look()) is not null).Should().Be(isOne);
    }

    // ---------- the headers ----------

    [Fact]
    public async Task HeadersTheInstallerLeftOut_ArePutThere()
    {
        var venv = Environment();
        var home = Path.Combine(_root, "python");
        MadeRepository.Write(home, @"include\Python.h", "python");
        MadeRepository.Write(home, @"include\cpython\code.h", "code");
        File.WriteAllText(Path.Combine(venv, "pyvenv.cfg"), $"home = {home}\n");
        var target = Path.Combine(venv, "Include");
        _tools.Answers = (_, a) => a.Contains("sysconfig") ? new ToolAnswer(0, System.Text.Json.JsonSerializer.Serialize(target) + "\r\n", "") : null;
        await Update();
        File.ReadAllText(Path.Combine(target, "cpython", "code.h")).Should().Be("code");
        File.Exists(Path.Combine(target, "Python.h")).Should().BeTrue();
    }

    [Fact]
    public async Task HeadersOutsideTheEnvironment_AreNobodysBusiness()
    {
        var venv = Environment();
        var (home, target) = (Path.Combine(_root, "python"), Path.Combine(_root, "elsewhere"));
        MadeRepository.Write(home, @"include\Python.h", "python");
        File.WriteAllText(Path.Combine(venv, "pyvenv.cfg"), $"home = {home}\n");
        _tools.Answers = (_, a) => a.Contains("sysconfig") ? new ToolAnswer(0, System.Text.Json.JsonSerializer.Serialize(target), "") : null;
        await Update();
        Directory.Exists(target).Should().BeFalse();
    }
}
