using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Machine;

/// <summary>What pip, git and ComfyUI print: one line of the log for many of theirs.</summary>
public sealed class EngineOutputTests
{
    private readonly TestLog _log = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));

    private EngineOutput Output() => new(_log.For<EngineOutputTests>(), "The installer", _clock);

    [Fact]
    public void Many_lines_are_one_line_every_two_seconds()
    {
        using var output = Output();

        for (var i = 1; i <= 200; i++)
        {
            output.Add($"Collecting package-{i}");
            if (i == 100) _clock.Advance(TimeSpan.FromSeconds(1));
        }

        _log.Log.Lines.Should().BeEmpty("the two seconds are not over");
        _clock.Advance(TimeSpan.FromSeconds(1));

        var line = _log.Line("The installer wrote 200 lines");
        line.Level.Should().Be(LineLevel.Debug);
        line.Detail.Should().StartWith("Collecting package-1\n").And.EndWith("Collecting package-200");
        _log.NoMessageHolds("package");

        output.Add("one more");
        _clock.Advance(TimeSpan.FromSeconds(2));
        _log.Line("The installer wrote 1 line").Detail.Should().Be("one more");
    }

    [Fact]
    public void Nothing_printed_is_no_line()
    {
        using var output = Output();
        output.Add("   ");
        output.Add("");

        _clock.Advance(TimeSpan.FromMinutes(1));
        output.Flush();

        _log.Log.Lines.Should().BeEmpty();
        output.Last.Should().BeNull();
    }

    [Theory]
    [InlineData("\u001b[31mERROR\u001b[0m: no", "ERROR: no")]
    [InlineData("\u001b]0;title\u0007text", "text")]
    [InlineData(" 10%|#   | 1/10\r 20%|##  | 2/10\r", " 20%|##  | 2/10")]
    [InlineData("bell\u0007 and\ttab", "bell and\ttab")]
    public void What_only_a_terminal_needs_is_taken_off(string printed, string kept)
    {
        using var output = Output();

        output.Add(printed);

        output.Last.Should().Be(kept);
    }

    // The SDK's own messages have several lines at times, and pip's end with two returns.
    [Fact]
    public void A_text_of_several_lines_keeps_all_of_them()
    {
        using var output = Output();

        output.Add("[pip] Failed to install packages (exit code 1)\r\r\n  the reason\r\n\r\n 10%\r 20%\r\nhint: last\n");

        output.Last.Should().Be("[pip] Failed to install packages (exit code 1)\n  the reason\n 20%\nhint: last");
    }

    [Fact]
    public void Last_has_the_last_fifty_lines_also_after_they_were_written()
    {
        using var output = Output();
        for (var i = 1; i <= 80; i++) output.Add($"line {i}");
        output.Flush();

        output.Last!.Split('\n').Should().HaveCount(50).And.StartWith("line 31").And.EndWith("line 80");
    }

    [Fact]
    public void Dispose_writes_the_rest_and_stops_the_clock()
    {
        var output = Output();
        output.Add("the last words");

        output.Dispose();

        _log.Line("The installer wrote 1 line").Detail.Should().Be("the last words");
        _clock.Timers.Should().Be(0);
        output.Add("too late");
        _clock.Timers.Should().Be(0);
    }

    // One noisy program must not fill the log's memory.
    [Fact]
    public void A_flood_is_cut()
    {
        using var output = Output();
        for (var i = 0; i < 5000; i++) output.Add("x");
        output.Flush();

        _log.Line("The installer wrote 5,000 lines").Detail!.Split('\n').Length.Should().BeLessThan(600);
    }
}
