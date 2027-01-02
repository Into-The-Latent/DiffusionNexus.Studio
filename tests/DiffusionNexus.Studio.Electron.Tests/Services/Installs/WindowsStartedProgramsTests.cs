using System.Diagnostics;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>Programs that run on without Studio (#166), with harmless scripts.</summary>
public sealed class WindowsStartedProgramsTests : IDisposable
{
    // Blanks, & and % in a path: cmd has a meaning for each of them.
    private readonly string _root = Directory.CreateTempSubdirectory("dnx started & 100% %TEMP% ").FullName;
    private readonly string _id = Guid.NewGuid().ToString("N");
    private readonly WindowsStartedPrograms _programs = new();

    public void Dispose()
    {
        _programs.End(_id);
        // A virus scanner may hold a program that has just ended, on a busy PC for longer than a few seconds.
        for (var i = 0; ; i++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (Exception ex) when (i < 600 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private string Output => Path.Combine(_root, "out.txt");

    private LaunchCommand Script(params string[] lines)
    {
        File.WriteAllLines(Path.Combine(_root, "run.bat"), ["@echo off", .. lines]);
        return LaunchPlan.For(new Installation(_id, "Mine", _root, InstallationKind.Other, "run.bat"), _ => true);
    }

    private string Written()
    {
        using var reader = new StreamReader(new FileStream(Output, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task AProgram_IsKnownAgainByAnotherStudio_AndCanBeEndedByIt()
    {
        _programs.IsRunning(_id).Should().BeFalse();
        _programs.Start(_id, Script("echo \"here %~dp0\"", "echo wrong 1>&2", "ping -n 120 127.0.0.1 >nul", "echo late"), Output).Should().BeTrue();

        // Nothing is kept between two calls, so this is what a Studio finds that has just been started.
        var later = new WindowsStartedPrograms();
        later.IsRunning(_id).Should().BeTrue();
        await Wait.Until(() => Written().Contains("wrong"), "both of its outputs are in the file");
        Written().Should().Contain($"here {_root}\\").And.NotContain("late");

        later.End(_id).Should().BeTrue();
        (later.IsRunning(_id), _programs.IsRunning(_id)).Should().Be((false, false));
    }

    [Fact]
    public void WhatRunsAlready_IsNotStartedTwice()
    {
        var command = Script("echo once", "ping -n 120 127.0.0.1 >nul");
        var started = new bool[8];
        Parallel.For(0, started.Length, i => started[i] = new WindowsStartedPrograms().Start(_id, command, Output));

        started.Count(s => s).Should().Be(1);
    }

    // npm starts node and node starts Python: what was started first may be gone when "Stop" is clicked.
    [Fact]
    public async Task WhatItHasStarted_BelongsToIt_AlsoWhenItIsGoneItself()
    {
        _programs.Start(_id, Script("start /b ping -n 120 127.0.0.1", "echo over"), Output);
        await Wait.Until(() => Written().Contains("over") && _programs.CountOf(_id) == 1, "the script to end");

        _programs.IsRunning(_id).Should().BeTrue();
        _programs.End(_id).Should().BeTrue();
        _programs.IsRunning(_id).Should().BeFalse();
    }

    // ComfyUI and Forge open their page themselves. When no browser was open, all of it is theirs, and with it whatever the user does there.
    [Fact]
    public async Task ABrowserItHasOpened_IsNeverEnded_NorWhatCameOfThat()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "web")).FullName;
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(folder, "browser.exe"));
        var programs = new WindowsStartedPrograms(() => [folder]);
        var marks = new[] { "1171", "1172" };
        try
        {
            programs.Start(_id, Script($"start \"\" /b \"%~dp0web\\browser.exe\" /d /c ping -n {marks[0]} 127.0.0.1", $"ping -n {marks[1]} 127.0.0.1"), Output);

            // The browser, its ping, the script, and its ping.
            await Wait.Until(() => new WindowsStartedPrograms(() => []).CountOf(_id) == 4, "all four of them");
            programs.CountOf(_id).Should().Be(2);
            var browser = Process.GetProcessesByName("browser").Single(p => p.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true);

            programs.End(_id).Should().BeTrue();
            browser.HasExited.Should().BeFalse();
            programs.IsRunning(_id).Should().BeFalse();
            Pings().Should().Be(1, "the browser's own goes on");
            browser.Kill(entireProcessTree: true);
            await browser.WaitForExitAsync();
        }
        finally
        {
            foreach (var left in Process.GetProcessesByName("browser").Where(p => p.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true)) left.Kill(entireProcessTree: true);
        }

        // Of this test alone: others ping as well.
        int Pings()
        {
            using var search = new System.Diagnostics.Process
            {
                StartInfo = new("powershell.exe", $"-NoProfile -Command \"@(Get-CimInstance Win32_Process -Filter \\\"Name='PING.EXE'\\\" | Where-Object {{ $_.CommandLine -match '{marks[0]}|{marks[1]}' }}).Count\"")
                    { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true }
            };
            search.Start();
            return int.Parse(search.StandardOutput.ReadToEnd().Trim());
        }
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --single-argument %1", @"C:\Program Files\Google\Chrome\Application")]
    [InlineData(@"C:\Browsers\Fire fox\firefox.exe -osint", @"C:\Browsers\Fire fox")]
    [InlineData(@"C:\Windows\System32\OpenWith.exe %1", null)]
    [InlineData(@"C:\Program Files\web.exe", null)]
    [InlineData(@"C:\web.exe", null)]
    [InlineData("firefox.exe", null)]
    [InlineData("\"C:\\broken", null)]
    [InlineData("", null)]
    public void ABrowsersFolder_IsItsOwn_NeverOneThatIsShared(string command, string? folder) => WindowsStartedPrograms.FolderOf(command).Should().Be(folder);

    [Fact]
    public async Task OneThatHasEnded_IsNotRunning_AndCanBeStartedAgain()
    {
        _programs.Start(_id, Script("echo first"), Output);
        await Wait.Until(() => !_programs.IsRunning(_id), "its end");

        _programs.Start(_id, Script("echo second"), Output).Should().BeTrue();
        await Wait.Until(() => !_programs.IsRunning(_id), "its end");
        Written().Should().Contain("second").And.NotContain("first");
        _programs.End(_id).Should().BeTrue("there is nothing to end");
    }

    // A "pause" at a script's end would wait for a key nobody can press.
    [Fact]
    public async Task ItNeverWaitsForAKey()
    {
        _programs.Start(_id, Script("pause", "echo after"), Output);
        await Wait.Until(() => Written().Contains("after"), "the script to go on");
    }

    [Fact]
    public async Task ItsVariables_AreAsAsked_AndNoneOfStudiosOwn()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_DNX_TEST", "studio");
        Environment.SetEnvironmentVariable("DNX_TEST_GONE", "pc");
        try
        {
            var command = Script("echo [%ASPNETCORE_DNX_TEST%][%DNX_TEST_GONE%][%DNX_TEST_NEW%]", "path");
            command = command with { Variables = new Dictionary<string, string?>(command.Variables) { ["DNX_TEST_GONE"] = null, ["DNX_TEST_NEW"] = "ü" }, PathFirst = @"X:\first" };
            _programs.Start(_id, command, Output);
            await Wait.Until(() => !_programs.IsRunning(_id), "its end");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_DNX_TEST", null);
            Environment.SetEnvironmentVariable("DNX_TEST_GONE", null);
        }

        Written().Should().StartWith("[][][").And.Contain(@"PATH=X:\first;");
    }

    [Fact]
    public void WhatWindowsDoesNotStart_IsSaid()
    {
        var start = () => _programs.Start(_id, Script("echo x") with { Folder = Path.Combine(_root, "gone") }, Output);
        start.Should().Throw<InstallationException>().WithMessage("Windows did not start it*");
        _programs.IsRunning(_id).Should().BeFalse();
    }

    [Fact]
    public async Task AProgramThatRunsFromAFolder_IsSeen_WhoeverStartedIt()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        var copy = Path.Combine(_root, "sub", "mine.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), copy);
        string[] folders = [_root, _root + "2", @"X:\none"];
        _programs.RunningFrom(folders).Should().BeEmpty();

        using var process = Process.Start(new ProcessStartInfo(copy, "-n 120 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            await Wait.Until(() => _programs.RunningFrom(folders).Count == 1, "the program to be seen");
            _programs.RunningFrom(folders).Should().Equal(_root);
        }
        finally
        {
            process.Kill();
            await process.WaitForExitAsync();
        }
    }

    // ---------- the tools of an update (#169) ----------

    private static readonly string Shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private ToolCall Tool(params string[] arguments) => new("cmd", _root, new Dictionary<string, string?> { ["DNX_SAYS"] = "green", ["PATHEXT"] = ".EXE" }, arguments);

    [Fact]
    public async Task ATool_WritesToTheEnd_AndItsCodeIsKnown()
    {
        File.WriteAllText(Output, "before\n");
        (await _programs.RunAsync(_id, Shell, Tool("/c", "echo %DNX_SAYS%& exit 3"), Output, CancellationToken.None)).Should().Be(3);
        (await _programs.RunAsync(_id, Shell, Tool("/c", "echo next"), Output, CancellationToken.None)).Should().Be(0);
        Written().ReplaceLineEndings("\n").Should().Be("before\ngreen\nnext\n");
        _programs.IsRunning(_id).Should().BeFalse();
    }

    [Fact]
    public async Task AToolThatIsStopped_EndsWithAllItHasStarted()
    {
        using var stop = new CancellationTokenSource();
        var run = _programs.RunAsync(_id, Shell, Tool("/c", "echo begun& ping -n 120 127.0.0.1 >nul"), Output, stop.Token);
        await Wait.Until(() => File.Exists(Output) && Written().Contains("begun"), "its first words");
        _programs.IsRunning(_id).Should().BeTrue();
        await stop.CancelAsync();
        await FluentActions.Awaiting(() => run).Should().ThrowAsync<OperationCanceledException>();
        _programs.IsRunning(_id).Should().BeFalse();
    }

    [Fact]
    public async Task AToolThatIsNotThere_IsSaid() =>
        await FluentActions.Awaiting(() => _programs.RunAsync(_id, Path.Combine(_root, "none.exe"), Tool(), Output, CancellationToken.None)).Should().ThrowAsync<InstallationException>();
}
