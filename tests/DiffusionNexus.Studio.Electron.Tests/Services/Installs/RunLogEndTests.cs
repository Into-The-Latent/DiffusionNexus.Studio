using DiffusionNexus.Studio.Electron.Services.Installs;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>How much of a run's log is shown and copied (#25).</summary>
public class RunLogEndTests
{
    [Theory]
    [InlineData("a\r\nb\r\n", 2)]
    [InlineData("a\nb", 2)]
    [InlineData("a", 1)]
    public void ALineBreakAtTheEnd_IsNoLineOfItsOwn(string log, int lines)
    {
        var end = RunLogEnd.ToShow(log);

        (end.Lines, end.All, end.IsWhole).Should().Be((lines, lines, true));
    }

    [Theory]
    [InlineData(1_000, true)]
    [InlineData(1_001, false)]
    public void AThousandLinesAreShown_AndNoMore(int lines, bool isWhole)
    {
        var end = RunLogEnd.ToShow(string.Join('\n', Enumerable.Range(1, lines)));

        (end.Lines, end.IsWhole).Should().Be((1_000, isWhole));
        end.Text.Should().EndWith($"{lines}");
    }

    // A backslash is two bytes on the way: 20 of them and the quotes and the line break do not fit into 40.
    [Fact]
    public void WhatIsCopied_IsMeasuredAsItTravels()
    {
        var path = new string('\\', 20);

        RunLogEnd.ToCopy($"first\n{path}", mostBytes: 40).Lines.Should().Be(0);
        RunLogEnd.ToCopy($"first\n{path}", mostBytes: 50).Should().Match<RunLogEnd>(e => e.Lines == 1 && e.All == 2 && e.Text == path);
        RunLogEnd.ToCopy($"first\n{path}", mostBytes: 100).IsWhole.Should().BeTrue();
    }
}
