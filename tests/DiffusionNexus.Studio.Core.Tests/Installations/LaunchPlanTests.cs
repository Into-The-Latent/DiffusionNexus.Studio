using DiffusionNexus.Studio.Core.Installations;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations;

/// <summary>How a program is started, and where its page is (#166).</summary>
public sealed class LaunchPlanTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dnx launch & 100%-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Installation Of(string? script, InstallationKind kind = InstallationKind.ComfyUi) => new("id", "Mine", _root, kind, script);

    private string Path_(params string[] parts) => Path.Combine([_root, .. parts]);

    private void Toolkit(string folder = "")
    {
        Directory.CreateDirectory(Path_(folder, "toolkit"));
        Directory.CreateDirectory(Path_(folder, "ui"));
        File.WriteAllText(Path_(folder, "run.py"), "");
        File.WriteAllText(Path_(folder, "ui", "package.json"), "{}");
    }

    [Fact]
    public void AScript_RunsInItsOwnFolder_AndItsPathIsNoPartOfTheCommand()
    {
        Directory.CreateDirectory(Path_("sub"));
        File.WriteAllText(Path_("sub", "run.bat"), "");

        var command = LaunchPlan.For(Of(@"sub\run.bat"), _ => true);

        command.Folder.Should().Be(Path_("sub"));
        command.CommandLine.Should().NotContain("run.bat").And.NotContain(_root, "cmd would take a percent sign in it for a variable");
        command.Variables[LaunchPlan.ScriptVariable].Should().Be(Path_("sub", "run.bat"));
        command.Variables.Should().Contain("PYTHONUNBUFFERED", "1").And.Contain("PYTHONIOENCODING", "utf-8");
    }

    [Fact]
    public void AnAiToolkit_IsStartedAsItsOwnScriptDoesIt()
    {
        Toolkit("AI-Toolkit");
        Directory.CreateDirectory(Path_("AI-Toolkit", "venv", "Scripts"));

        var command = LaunchPlan.For(Of(null, InstallationKind.AiToolkit), _ => true);

        command.Folder.Should().Be(Path_("AI-Toolkit", "ui"));
        command.CommandLine.Should().Contain("npm run build_and_start");
        command.Variables["VIRTUAL_ENV"].Should().Be(Path_("AI-Toolkit", "venv"));
        command.PathFirst.Should().Be(Path_("AI-Toolkit", "venv", "Scripts"));
        command.Variables.Should().ContainKey("PYTHONHOME").WhoseValue.Should().BeNull("a Python of the PC must not mix in");
        command.Variables["BROWSER"].Should().Be("none");
    }

    [Fact]
    public void WhatCannotBeStarted_SaysWhy()
    {
        Say(Of("run.bat") with { Folder = Path_("gone") }).Should().Be("Its folder is not there.");
        Say(Of("run.bat")).Should().Be("What it is started with is not there any more: run.bat.");
        Say(Of(null)).Should().Be("Nobody has said yet what it is started with.");
        Say(Of(null, InstallationKind.AiToolkit)).Should().Be("AI-Toolkit's page (the folder ui) is not in its folder.");

        Toolkit();
        Say(Of(null, InstallationKind.AiToolkit), hasNode: false).Should().Be("AI-Toolkit needs Node.js, and Studio does not find it on this PC. If you have just installed it, restart Studio.");
    }

    // A settings file says what is run: nothing but a script or a program, and of that folder.
    [Theory]
    [InlineData("notes.txt")]
    [InlineData(@"..\..\run.bat")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"\\server\share\run.bat")]
    public void OnlyAScriptOfItsFolder_IsStarted(string script)
    {
        File.WriteAllText(Path_("notes.txt"), "");
        Say(Of(script)).Should().Be("Studio starts only scripts and programs of the installation's own folder.");
    }

    private static string Say(Installation installation, bool hasNode = true)
    {
        var start = () => LaunchPlan.For(installation, _ => hasNode);
        return start.Should().Throw<InstallationException>().Which.Message;
    }

    // ---------- its page ----------

    [Theory]
    [InlineData(InstallationKind.ComfyUi, "Starting server\n\nTo see the GUI go to: http://127.0.0.1:8188\n", "http://127.0.0.1:8188")]
    [InlineData(InstallationKind.ComfyUi, "[Node] asking http://127.0.0.1:11434 …\nTo see the GUI go to: http://0.0.0.0:8189", "http://127.0.0.1:8189")]
    [InlineData(InstallationKind.ComfyUi, "[Node] asking http://127.0.0.1:11434 …", null)]
    [InlineData(InstallationKind.Forge, "Running on local URL:  http://127.0.0.1:7860", "http://127.0.0.1:7860")]
    [InlineData(InstallationKind.Forge, "Running on public URL: https://abc.gradio.live", null)]
    [InlineData(InstallationKind.Other, "see https://github.com/x:443 and http://192.168.0.4:80\nserving at http://localhost:5000/", "http://localhost:5000")]
    [InlineData(InstallationKind.Other, "http://localhost:99999", null)]
    [InlineData(InstallationKind.Other, "http://localhost:80.evil.example/", null)]
    [InlineData(InstallationKind.Other, "", null)]
    [InlineData(InstallationKind.InvokeAi, "Uvicorn running on \u001b[1mhttp://127.0.0.1:9090\u001b[0m (Press CTRL+C to quit)", "http://127.0.0.1:9090")]
    public void ItsPage_IsWhereItSaysItself_AndOnThisPcOnly(InstallationKind kind, string output, string? address) =>
        ProgramOutput.AddressIn(output, kind).Should().Be(address);

    [Theory]
    [InlineData("To see the GUI go to: http://192.168.1.5:8188", true)]
    [InlineData("To see the GUI go to: http://[::1]:8188", true)]
    [InlineData("Running on public URL: https://abc.gradio.live", true)]
    [InlineData("http://192.168.1.5:8188 is not where it is running on", false)]
    [InlineData("", false)]
    public void ThatItIsThere_IsSaidAlsoWithAnotherAddress(string output, bool expected) => ProgramOutput.SaysItIsThere(output).Should().Be(expected);

    [Fact]
    public void AnAiToolkitsPage_IsAlwaysAtTheSamePlace() => ProgramOutput.AddressIn("", InstallationKind.AiToolkit).Should().Be("http://127.0.0.1:8675");

    [Fact]
    public void WhatIsShown_HasNoTerminalCodes_AndOfALineThatWasRewrittenItsEnd() =>
        ProgramOutput.Clean("\u001b[92mStart\u001b[0m\r\n\u001b]0;title\u0007 10%\r 50%\r100%\r\nend\b\u0001\tx").Should().Be("Start\n100%\nend\tx");

    [Fact]
    public void EveryKind_HasANameAndAPurpose()
    {
        foreach (var kind in Enum.GetValues<InstallationKind>())
        {
            InstallationKinds.Name(kind).Should().NotBeNullOrWhiteSpace();
            InstallationKinds.Purpose(kind).Should().NotBeNullOrWhiteSpace();
        }
    }
}
