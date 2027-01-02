using DiffusionNexus.Studio.Core.Installations;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations;

/// <summary>What a folder is, and what it is started with (#166).</summary>
public sealed class InstallationFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dnx-installations-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string File_(string path, string text = "")
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private void Folder(string path) => Directory.CreateDirectory(Path.Combine(_root, path));

    private void Remote(string folder, string address) => File_(Path.Combine(folder, ".git", "config"), $"[core]\n\tbare = false\n[remote \"origin\"]\n\turl = {address}\n\tfetch = x\n[branch \"main\"]\n");

    private FolderLook Look(string path = "") => InstallationFolder.Look(Path.Combine(_root, path));

    [Theory]
    [InlineData("https://github.com/ostris/ai-toolkit.git", InstallationKind.AiToolkit)]
    [InlineData("https://github.com/comfyanonymous/ComfyUI.git", InstallationKind.ComfyUi)]
    [InlineData("git@github.com:Comfy-Org/ComfyUI", InstallationKind.ComfyUi)]
    [InlineData("https://github.com/lllyasviel/stable-diffusion-webui-forge", InstallationKind.Forge)]
    [InlineData("https://github.com/Panchovix/stable-diffusion-webui-reForge.git", InstallationKind.Forge)]
    [InlineData("https://github.com/AUTOMATIC1111/stable-diffusion-webui.git/", InstallationKind.Automatic1111)]
    [InlineData("https://github.com/lllyasviel/Fooocus.git", InstallationKind.Fooocus)]
    [InlineData("https://github.com/invoke-ai/InvokeAI.git", InstallationKind.InvokeAi)]
    [InlineData("https://github.com/mcmonkeyprojects/SwarmUI", InstallationKind.SwarmUi)]
    [InlineData("https://github.com/cocktailpeanut/fluxgym", InstallationKind.FluxGym)]
    [InlineData("https://github.com/ace-step/ACE-Step-1.5", InstallationKind.AceStep)]
    [InlineData("https://github.com/ace-step/ACE-Step.git", InstallationKind.AceStep)]
    [InlineData("https://github.com/somebody/ComfyUI_ACE-Step", InstallationKind.Other)]
    [InlineData("https://github.com/somebody/ComfyUI-Manager.git", InstallationKind.Other)]
    [InlineData("https://github.com/ComfyUI/something-else", InstallationKind.Other)]
    public void TheRepositoryItCameFrom_SaysWhatItIs(string address, InstallationKind kind)
    {
        Remote("", address);
        Look().Kind.Should().Be(kind);
    }

    [Theory]
    [InlineData(InstallationKind.Forge, "modules_forge/", "modules/", "webui.py")]
    [InlineData(InstallationKind.Automatic1111, "modules/", "webui.py")]
    [InlineData(InstallationKind.ComfyUi, "comfy/", "main.py")]
    [InlineData(InstallationKind.ComfyUi, "ComfyUI/comfy/", "python_embeded/")]
    [InlineData(InstallationKind.Fooocus, "fooocus_version.py")]
    [InlineData(InstallationKind.InvokeAi, "invokeai.yaml")]
    [InlineData(InstallationKind.SwarmUi, "launchtools/", "src/")]
    [InlineData(InstallationKind.AiToolkit, "toolkit/", "run.py")]
    [InlineData(InstallationKind.AiToolkit, "AI-Toolkit/toolkit/", "AI-Toolkit/run.py")]
    [InlineData(InstallationKind.AceStep, "acestep/", "pyproject.toml")]
    [InlineData(InstallationKind.Other, "acestep/")]
    [InlineData(InstallationKind.Other, "readme.txt")]
    public void WithoutARepository_ItsFilesDo(InstallationKind kind, params string[] parts)
    {
        foreach (var part in parts)
        {
            if (part.EndsWith('/')) Folder(part);
            else File_(part);
        }

        Look().Kind.Should().Be(kind);
    }

    // The folder all of them lie in is none of them.
    [Fact]
    public void AFolderWithSeveralInIt_IsNoneOfThem()
    {
        Remote("ComfyUI", "https://github.com/comfyanonymous/ComfyUI");
        Remote("ai-toolkit", "https://github.com/ostris/ai-toolkit");
        Folder(@"ai-toolkit\toolkit");
        File_(@"ai-toolkit\run.py");

        Look().Kind.Should().Be(InstallationKind.Other);
        InstallationFolder.ToolkitRoot(Path.Combine(_root, "ai-toolkit")).Should().Be(Path.Combine(_root, "ai-toolkit"));
    }

    [Fact]
    public void TheBestScriptComesFirst_AndWhatIsNoStartNeverComes()
    {
        Folder(@"AI-Toolkit\toolkit");
        foreach (var name in new[] { "F-This-Noise.bat", "Update-AI-Toolkit.bat", "Update-AI-Toolkit-Legacy.bat", "install.cmd", "uninstall.bat", "abc.bat", "Start-AI-Toolkit.bat", @"AI-Toolkit\run_windows.bat", @"AI-Toolkit\run.py", "notes.txt" }) File_(name);

        var look = Look();
        look.Kind.Should().Be(InstallationKind.AiToolkit);
        look.Scripts.Should().Equal("Start-AI-Toolkit.bat", @"AI-Toolkit\run_windows.bat", "abc.bat");
    }

    // The second one has no page to open.
    [Fact]
    public void AceStep_IsStartedWithItsPage_NotWithItsInterface()
    {
        Folder(@"ACE-Step-1.5\acestep");
        foreach (var name in new[] { "pyproject.toml", "Start-ACE-Step-API.bat", "Start-ACE-Step.bat", "start_gradio_ui.bat" }) File_(Path.Combine("ACE-Step-1.5", name));

        var look = Look();
        (look.Kind, look.Best).Should().Be((InstallationKind.AceStep, @"ACE-Step-1.5\Start-ACE-Step.bat"));
        (InstallationKinds.Name(look.Kind), InstallationKinds.Purpose(look.Kind)).Should().Be(("ACE-Step", "Makes music"));
    }

    [Theory]
    [InlineData("comfy-install-windows.bat", true)]
    [InlineData("git_update.bat", true)]
    [InlineData("reinstall.bat", true)]
    [InlineData("KillPython.cmd", true)]
    [InlineData(@"tools\setup.bat", true)]
    [InlineData("updateall.bat", true)]
    [InlineData("clean_outputs.bat", true)]
    [InlineData("delete_models.bat", true)]
    [InlineData("webui-user.bat", false)]
    [InlineData("launch-windows.bat", false)]
    [InlineData("skill_server.bat", false)]
    public void WhatInstallsUpdatesOrEnds_IsNoStart(string script, bool expected) => InstallationFolder.IsNoStart(script).Should().Be(expected);

    // A script nobody knows may do anything: the user says which one it is.
    [Fact]
    public void OnlyAUsualNameIsProposed_OrTheOnlyOne()
    {
        File_("beta.bat");
        Look().Best.Should().Be("beta.bat");
        File_("alpha.bat");
        (Look().Best, Look().CanStart).Should().Be((null, false));
        File_("start.bat");
        (Look().Best, Look().CanStart).Should().Be(("start.bat", true));
    }

    [Fact]
    public void ItsProgramsRunFrom_ItsFolder_AndFromThePythonOfThePackageItsScriptIsIn()
    {
        InstallationFolder.ProgramFolders(new Installation("", "", @"X:\p\ComfyUI", InstallationKind.ComfyUi, @"..\run_cpu.bat")).Should().Equal(@"X:\p\ComfyUI", @"X:\p\python_embeded", @"X:\p\python_embedded");
        InstallationFolder.ProgramFolders(new Installation("", "", @"X:\p", InstallationKind.ComfyUi, "run_cpu.bat")).Should().Equal(@"X:\p");
        InstallationFolder.ProgramFolders(new Installation("", "", @"X:\p", InstallationKind.AiToolkit, null)).Should().Equal(@"X:\p");
    }

    // The folder in ComfyUI's own package: its scripts lie one up.
    [Fact]
    public void ScriptsOneUp_AreFoundForThePackageOfComfyUi()
    {
        Folder("python_embeded");
        Folder(@"ComfyUI\comfy");
        File_("run_cpu.bat");
        File_("run_nvidia_gpu.bat");
        File_(@"update\update_comfyui.bat");

        Look("ComfyUI").Scripts.Should().Equal(@"..\run_nvidia_gpu.bat", @"..\run_cpu.bat");
        Look().Scripts.Should().Equal("run_nvidia_gpu.bat", "run_cpu.bat");
    }

    [Fact]
    public void AnAiToolkit_CanBeStartedDirectly_WhenItsPageIsThere()
    {
        Folder("toolkit");
        File_("run.py");
        Look().CanStartDirectly.Should().BeFalse();

        File_(@"ui\package.json", "{}");
        Look().CanStartDirectly.Should().BeTrue();
    }

    [Fact]
    public void ItsPicturesAre_WhereTheScriptPutsThem_ElseWhereTheyUsuallyAre()
    {
        Folder("comfy");
        Look().Pictures.Should().BeNull("there is no such folder yet");

        Folder("output");
        Look().Pictures.Should().Be(Path.Combine(_root, "output"));

        Folder("else where");
        File_("run_nvidia.bat", $"@echo off\r\nREM --output-directory X:\\no\r\npython main.py --output-directory \"{_root}\\else where\" --listen\r\n");
        Look().Pictures.Should().Be(Path.Combine(_root, "else where"));

        File_("run_nvidia.bat", $"python main.py --output-directory={_root}\\output --listen\r\n");
        Look().Pictures.Should().Be(Path.Combine(_root, "output"));
    }

    [Theory]
    [InlineData(@"X:\not\there")]
    [InlineData("")]
    [InlineData("relative")]
    [InlineData("a\0b")]
    public void AFolderThatIsNoFolder_IsNothing_AndNoError(string folder)
    {
        InstallationFolder.Look(folder).Should().BeEquivalentTo(FolderLook.Nothing);
        InstallationFolder.ToolkitRoot(folder).Should().BeNull();
    }
}
