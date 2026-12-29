using System.ComponentModel;
using System.Diagnostics;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Machine;

/// <summary>What ends with Studio. Real programs: cmd and ping, which start at once also on a slow PC (a PowerShell took over a minute on GitHub, #124).</summary>
public sealed class ChildProcessesTests : IDisposable
{
    private readonly ChildProcesses _children = new();
    private Process? _program;

    public void Dispose()
    {
        _children.Dispose();
        if (_program is null) return;
        try { _program.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException) { }
        _program.Dispose();
    }

    // The python.exe of an environment only starts the real one, at once. On a busy PC that is there before Studio has said that the first one is its own.
    [Fact]
    public async Task What_it_started_before_it_was_added_ends_with_Studio_as_well()
    {
        _program = Process.Start(new ProcessStartInfo("cmd.exe", "/c cmd /c ping -n 600 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        Process? found = null;
        await Wait.Until(() => (found = GrandchildOf(_program.Id, "ping")) is not null, "the ping that the second cmd starts");
        using var last = found!;

        _children.Add(_program).Should().BeTrue();

        _children.Holds(last.Id).Should().BeTrue();
        _children.Dispose();
        await last.WaitForExitAsync().WaitAsync(Wait.Guard);
    }

    private static Process? GrandchildOf(int id, string name)
    {
        Process? found = null;
        foreach (var process in Process.GetProcessesByName(name))
        {
            if (found is null && ParentOf(ParentOf(process.Id)) == id) found = process;
            else process.Dispose();
        }

        return found;
    }

    private static int? ParentOf(int? id)
    {
        if (id is null) return null;
        try
        {
            using var process = Process.GetProcessById(id.Value);
            return ChildProcesses.ParentOf(process);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null; // it has ended, or it is somebody else's
        }
    }

    // Windows gives a process number again, and a program keeps the number of the one that started it, also when that one is long gone.
    [Theory]
    [InlineData(7, 0, true)]
    [InlineData(7, 5, true)]
    [InlineData(7, -1, false)]
    [InlineData(8, 5, false)]
    [InlineData(null, 5, false)]
    public void A_program_that_only_has_the_number_of_a_former_one_is_not_a_child(int? itsParent, int millisecondsLater, bool isChild)
    {
        var began = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        ChildProcesses.IsChild(itsParent, began.AddMilliseconds(millisecondsLater), 7, began).Should().Be(isChild);
    }

    [Fact]
    public void Studio_itself_and_what_else_it_started_stay_outside()
    {
        using var other = Process.Start(new ProcessStartInfo("ping.exe", "-n 600 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            _program = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 600 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;

            _children.Add(_program).Should().BeTrue();

            _children.Holds(Environment.ProcessId).Should().BeFalse();
            _children.Holds(other.Id).Should().BeFalse();
        }
        finally
        {
            other.Kill();
        }
    }
}
