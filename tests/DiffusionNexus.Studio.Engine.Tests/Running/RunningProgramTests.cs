using System.Diagnostics;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Running;

/// <summary>Real programs, all of them cmd or ping.</summary>
public sealed class RunningProgramTests : IDisposable
{
    private readonly ChildProcesses _children = new();
    private readonly List<string> _lines = [];

    public void Dispose() => _children.Dispose();

    private RunningProgram Start(string arguments) =>
        RunningProgram.Start(_children, new ProcessStartInfo("cmd.exe", arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }, line => { lock (_lines) _lines.Add(line.Trim()); });

    [Fact]
    public async Task Its_lines_and_its_exit_code_arrive()
    {
        var program = Start("/c echo one& echo two 1>&2& exit 7");

        (await program.Exited.WaitAsync(Wait.Guard)).Should().Be(7);
        _lines.Should().BeEquivalentTo("one", "two");
        program.Id.Should().BePositive();
        program.Invoking(p => p.End()).Should().NotThrow();
    }

    [Fact]
    public async Task Ending_it_ends_what_it_started()
    {
        var program = Start("/c ping -n 600 127.0.0.1");
        await Wait.Until(() => _children.Running >= 2, "cmd and its ping");

        program.End();

        await program.Exited.WaitAsync(Wait.Guard);
        await Wait.Until(() => _children.Running == 0, "both to end");
    }

    [Fact]
    public async Task It_ends_with_Studio()
    {
        var program = Start("/c ping -n 600 127.0.0.1");
        await Wait.Until(() => _children.Running >= 2, "cmd and its ping");

        _children.Dispose();

        await program.Exited.WaitAsync(Wait.Guard);
    }
}
