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

    private RunningProgram Start(string arguments, Action? before = null, TimeSpan? mostToHear = null) =>
        RunningProgram.Start(_children, new ProcessStartInfo("cmd.exe", arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }, line =>
        {
            before?.Invoke();
            lock (_lines) _lines.Add(line.Trim());
        }, mostToHear);

    [Fact]
    public async Task Its_lines_and_its_exit_code_arrive()
    {
        var program = Start("/c echo one& echo two 1>&2& exit 7");

        (await program.Exited.WaitAsync(Wait.Guard)).Should().Be(7);
        await program.AllSaid.WaitAsync(Wait.Guard);
        _lines.Should().BeEquivalentTo("one", "two");
        program.Id.Should().BePositive();
        program.Invoking(p => p.End()).Should().NotThrow();
    }

    // On a busy PC. The last lines of an engine that did not start hold the reason.
    [Fact]
    public async Task Its_last_lines_arrive_also_when_they_take_their_time()
    {
        var isSlow = true;
        var program = Start("/c echo one& echo two", () =>
        {
            if (isSlow) Thread.Sleep(1500);
            isSlow = false;
        }, Wait.Guard);

        await program.AllSaid.WaitAsync(Wait.Guard);

        lock (_lines) _lines.Should().Equal("one", "two");
    }

    // A program it has started and left behind has the same output. That it has ended must not wait for that: whoever asks the engine something would ask one that is gone.
    [Fact]
    public async Task Its_end_is_said_at_once_also_when_its_output_is_still_held()
    {
        var program = Start("/c start /b ping -n 600 127.0.0.1", mostToHear: Timeout.InfiniteTimeSpan);

        await program.Exited.WaitAsync(Wait.Guard);

        program.AllSaid.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task Its_last_lines_are_not_waited_for_for_ever()
    {
        var program = Start("/c start /b ping -n 600 127.0.0.1", mostToHear: TimeSpan.FromMilliseconds(100));

        await program.AllSaid.WaitAsync(Wait.Guard);

        _children.Running.Should().BePositive();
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
