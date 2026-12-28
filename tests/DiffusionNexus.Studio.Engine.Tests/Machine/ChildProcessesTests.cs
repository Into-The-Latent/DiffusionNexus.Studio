using System.Diagnostics;
using System.Globalization;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Machine;

/// <summary>What ends with Studio. Real programs: cmd, and a PowerShell that says which process it is.</summary>
public sealed class ChildProcessesTests : IDisposable
{
    private readonly ChildProcesses _children = new();
    private Process? _program;

    public void Dispose()
    {
        _children.Dispose();
        if (_program is null) return;
        try { _program.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        _program.Dispose();
    }

    // The python.exe of an environment only starts the real one, at once. On a busy PC that is there before Studio has said that the first one is its own.
    [Fact]
    public async Task What_it_started_before_it_was_added_ends_with_Studio_as_well()
    {
        _program = Process.Start(new ProcessStartInfo("cmd.exe", "/c cmd /c powershell -NoProfile -Command \"$PID; Start-Sleep 600\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
        })!;
        var said = await _program.StandardOutput.ReadLineAsync().WaitAsync(Wait.Guard);
        using var last = Process.GetProcessById(int.Parse(said!, CultureInfo.InvariantCulture));

        _children.Add(_program).Should().BeTrue();

        _children.Holds(last.Id).Should().BeTrue();
        _children.Dispose();
        await last.WaitForExitAsync().WaitAsync(Wait.Guard);
    }

    // Windows gives a process number again, and a program keeps the number of the one that started it, also when that one is long gone.
    [Fact]
    public void A_program_that_only_has_the_number_of_a_former_one_is_not_a_child()
    {
        var began = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        (int Id, int Parent)[] all = [(10, 7), (11, 7), (12, 7), (13, 8), (7, 1)];
        var started = new Dictionary<int, DateTime> { [10] = began.AddMilliseconds(5), [11] = began.AddHours(-3), [13] = began.AddSeconds(1), [7] = began };

        ChildProcesses.ChildrenOf(7, began, all, id => started.TryGetValue(id, out var at) ? at : null).Should().Equal(10);
    }
}
