using System.Diagnostics;
using System.Text;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Machine;

/// <summary>The SDK's programs, run by Studio: they answer as the SDK expects, and none of them outlives Studio. Real processes, all of them cmd or ping.</summary>
public sealed class ProgramRunnerTests : IDisposable
{
    private readonly ChildProcesses _children = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("dn studio ü ").FullName;

    public void Dispose()
    {
        _children.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A process that is just ending still has its folder and its own file open: Windows tidies the temporary folder.
        }
    }

    private ProgramRunner Runner() => new(_children);

    private ProcessRunOptions Cmd(string command) => new() { FileName = "cmd.exe", Arguments = $"/c {command}", WorkingDirectory = _folder };

    [Fact]
    public async Task A_program_answers_with_its_lines_and_its_code()
    {
        List<string> output = [], errors = [];

        var result = await Runner().RunWithOutputAsync(Cmd("echo one& echo two& echo wrong 1>&2& exit 3"), Locked(output), Locked(errors));

        (result.ExitCode, result.IsSuccess).Should().Be((3, false));
        output.Should().Equal("one", "two");
        errors.Select(e => e.Trim()).Should().Equal("wrong");
        result.StandardOutput.Should().Be("one" + Environment.NewLine + "two");
        result.StandardError.Trim().Should().Be("wrong");
    }

    [Fact]
    public async Task Studio_knows_its_own_programs_from_the_users()
    {
        using var stop = new CancellationTokenSource();
        using var others = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            using var mine = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
            _children.Add(mine).Should().BeTrue();

            _children.Holds(mine.Id).Should().BeTrue();
            _children.Holds(others.Id).Should().BeFalse();
            _children.Holds(int.MaxValue).Should().BeFalse();
            await stop.CancelAsync();
        }
        finally
        {
            others.Kill();
        }
    }

    [Fact]
    public async Task Its_folder_and_its_surroundings_are_the_ones_asked_for()
    {
        var options = Cmd("cd& echo %DN_TEST%") with
        {
            EnvironmentVariables = new Dictionary<string, string> { ["DN_TEST"] = "here" },
        };

        var result = await Runner().RunAsync(options);

        result.StandardOutput.Should().EndWith("here").And.Contain("dn studio");
    }

    [Fact]
    public async Task Umlauts_come_through_in_the_encoding_asked_for()
    {
        var file = Path.Combine(_folder, "text.txt");
        await File.WriteAllTextAsync(file, "Jürgen", new UTF8Encoding(false));

        (await Runner().RunAsync(Cmd("type text.txt") with { OutputEncoding = Encoding.UTF8 })).StandardOutput.Should().Be("Jürgen");
    }

    [Fact]
    public async Task A_carriage_return_ends_a_line_when_asked()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, "bar.txt"), "10%\r20%\r30%\r\ndone");
        List<string> errors = [];

        await Runner().RunWithOutputAsync(Cmd("type bar.txt 1>&2") with { SplitStderrOnCarriageReturn = true }, null, Locked(errors));

        errors.Should().Equal("10%", "20%", "30%", "done");
    }

    [Fact]
    public async Task A_program_that_takes_too_long_is_ended_and_no_exception()
    {
        var result = await Runner().RunAsync(Cmd("echo begun& ping -n 60 127.0.0.1 >nul") with { Timeout = TimeSpan.FromMilliseconds(800) });

        result.ExitCode.Should().Be(-1);
        result.StandardError.Should().Contain("timed out");
    }

    [Fact]
    public async Task Stopping_ends_the_program_and_what_it_started()
    {
        using var stop = new CancellationTokenSource();
        var run = Runner().RunWithOutputAsync(Cmd("echo begun& ping -n 60 127.0.0.1"), line =>
        {
            if (line.Trim() == "begun") stop.CancelAfter(300);
        }, null, stop.Token);

        await FluentActions.Awaiting(() => run).Should().ThrowAsync<OperationCanceledException>();
        await Wait.Until(() => _children.Running == 0, "cmd and its ping to end");
    }

    // It has ended, and something it started holds its output: that is not waited for longer than the user or the SDK allows.
    [Fact]
    public async Task Stopping_ends_the_wait_for_what_an_ended_program_started()
    {
        using var stop = new CancellationTokenSource();
        var run = Runner().RunWithOutputAsync(Cmd("start /b ping -n 60 127.0.0.1& echo begun"), line =>
        {
            if (line.Trim() == "begun") stop.CancelAfter(500);
        }, null, stop.Token);

        await FluentActions.Awaiting(() => run.WaitAsync(TimeSpan.FromSeconds(30))).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task A_program_that_ended_in_time_keeps_its_code_when_its_output_does_not_end()
    {
        // It has to have ended by then, also on a busy PC: 2 seconds were not enough there once (#178).
        var result = await Runner().RunAsync(Cmd("start /b ping -n 600 127.0.0.1& echo begun& exit 3") with { Timeout = TimeSpan.FromSeconds(15) })
            .WaitAsync(Wait.Guard);

        result.ExitCode.Should().Be(3);
        result.StandardOutput.Should().Contain("begun");
    }

    [Fact]
    public async Task A_folder_with_an_emoji_is_one_like_any_other()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "Kätzchen 🐱")).FullName;

        var result = await Runner().RunAsync(Cmd("echo x>made.txt") with { WorkingDirectory = folder });

        result.ExitCode.Should().Be(0);
        File.Exists(Path.Combine(folder, "made.txt")).Should().BeTrue();
    }

    // Windows would leave it running when Studio crashes: nobody else would ever say so.
    [Fact]
    public async Task A_program_that_would_outlive_studio_is_told_once_and_one_that_has_ended_is_not()
    {
        var log = new TestLog();
        var children = new ChildProcesses(log.For<ChildProcesses>());
        children.Dispose();
        using var over = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true, UseShellExecute = false })!;
        await over.WaitForExitAsync();
        children.Add(over).Should().BeFalse();
        log.Log.Lines.Should().BeEmpty();

        using var going = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            children.Add(going).Should().BeFalse();
            children.Add(going).Should().BeFalse();
        }
        finally
        {
            going.Kill();
        }

        var line = log.Log.Lines.Should().ContainSingle().Subject;
        (line.Level, line.Message).Should().Be((LineLevel.Warning, "Windows does not end a program of Studio's when Studio is ended"));
        line.Detail.Should().Contain("PING", AtLeast.Once()).And.Contain(going.Id.ToString());
    }

    [Fact]
    public async Task A_program_that_is_not_there_throws_as_the_sdk_expects() =>
        await FluentActions.Awaiting(() => Runner().RunAsync(new ProcessRunOptions { FileName = "no-such-program-here.exe" }))
            .Should().ThrowAsync<System.ComponentModel.Win32Exception>();

    // The heart of it: Windows closes the handle when Studio ends, however it ends.
    [Fact]
    public async Task When_studio_goes_every_program_and_its_children_go()
    {
        var children = new ChildProcesses();
        using var cmd = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 120 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        children.Add(cmd).Should().BeTrue();
        await Wait.Until(() => children.Running >= 2, "cmd to have started its ping");

        children.Dispose();

        await cmd.WaitForExitAsync().WaitAsync(Wait.Guard);
        cmd.HasExited.Should().BeTrue();
    }

    // Installers of Windows' own things: ending one in the middle leaves the PC half changed.
    [Theory]
    [InlineData(@"C:\Temp\DiffusionNexusInstaller\GitInstaller.exe", true)]
    [InlineData(@"C:\Temp\vc_redist.x64.exe", true)]
    [InlineData("winget", true)]
    [InlineData(@"C:\Temp\DiffusionNexusInstaller\python-3.10.11-amd64.exe", true)]
    [InlineData(@"C:\Python310\python.exe", false)]
    [InlineData(@"E:\Engine\ComfyUI\venv\Scripts\pip.exe", false)]
    [InlineData("git", false)]
    public void An_installer_of_windows_is_left_alone(string program, bool isSetup) => ProgramRunner.IsSetup(program).Should().Be(isSetup);

    [Fact]
    public async Task Stopping_does_not_end_an_installer_of_windows()
    {
        // Named like one of them: a copy of cmd that leaves a file when it got to its end.
        var setup = Path.Combine(_folder, "vc_redist.x64.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), setup);
        var done = Path.Combine(_folder, "done.txt");
        using var stop = new CancellationTokenSource();

        var run = Runner().RunWithOutputAsync(
            new ProcessRunOptions { FileName = setup, Arguments = "/c echo begun& ping -n 3 127.0.0.1 >nul& echo x>done.txt", WorkingDirectory = _folder },
            line =>
            {
                if (line.Trim() == "begun") stop.Cancel();
            }, null, stop.Token);

        await FluentActions.Awaiting(() => run).Should().ThrowAsync<OperationCanceledException>();
        await Wait.Until(() => File.Exists(done), "the installer to get to its end");
    }

    private static Action<string> Locked(List<string> lines) => line =>
    {
        lock (lines) lines.Add(line);
    };
}
