using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Machine;

/// <summary>What is free on the card, and which programs hold the rest.</summary>
public sealed class GraphicsMemoryTests
{
    private const long Mebibyte = 1L << 20;
    private static readonly GraphicsCard Card = new(1, "NVIDIA GeForce X", 24564 * Mebibyte, "591.44", new Version(8, 9));

    private readonly FakePrograms _programs = new() { Answer = _ => FakePrograms.Says("3072\r\n") };
    private List<(int ProcessId, long Bytes)>? _counters = [];
    private readonly Dictionary<int, string> _names = new() { [10] = "blender", [11] = "chrome", [12] = "chrome", [13] = "dwm" };

    private GraphicsMemory Memory() => new(_programs, () => _counters, id => _names.GetValueOrDefault(id), id => id is 20 or 21);

    [Fact]
    public async Task Look_names_the_programs_that_hold_the_most()
    {
        _counters = [(11, 300 * Mebibyte), (10, 9000 * Mebibyte), (12, 150 * Mebibyte), (10, 1000 * Mebibyte), (13, 180 * Mebibyte), (99, 5000 * Mebibyte)];

        var memory = await Memory().LookAsync(Card, CancellationToken.None);

        memory!.FreeBytes.Should().Be(3072 * Mebibyte);
        memory.Programs.Should().Equal(new MemoryUser("blender", 10000 * Mebibyte), new MemoryUser("chrome", 450 * Mebibyte));
        _programs.Runs.Should().ContainSingle().Which.Arguments.Should().Be("--id=1 --query-gpu=memory.free --format=csv,noheader,nounits");
    }

    [Fact]
    public async Task Look_counts_what_the_engine_holds_and_does_not_name_it()
    {
        _names[20] = _names[21] = "python";
        _counters = [(20, 400 * Mebibyte), (10, 9000 * Mebibyte), (21, 100 * Mebibyte)];

        var memory = await Memory().LookAsync(Card, CancellationToken.None);

        memory!.EngineBytes.Should().Be(500 * Mebibyte);
        memory.Programs.Should().Equal(new MemoryUser("blender", 9000 * Mebibyte));
    }

    [Fact]
    public async Task Look_without_counters_still_knows_what_is_free()
    {
        _counters = null;

        var memory = await Memory().LookAsync(Card, CancellationToken.None);

        memory!.FreeBytes.Should().Be(3072 * Mebibyte);
        memory.Programs.Should().BeEmpty();
    }

    [Theory]
    [InlineData("[N/A]", 0)]
    [InlineData("", 9)]
    public async Task Look_without_an_answer_is_unknown(string output, int exitCode)
    {
        _programs.Answer = _ => FakePrograms.Says(output, exitCode);

        (await Memory().LookAsync(Card, CancellationToken.None)).Should().BeNull();
    }

    [Theory]
    [InlineData("pid_1234_luid_0x00000000_0x0000E5C3_phys_0", 1234)]
    [InlineData("pid_4_luid_0x00000000_0x0000E5C3_phys_0", 4)]
    [InlineData("_Total", null)]
    [InlineData("pid_x_luid_0", null)]
    public void The_process_number_is_in_the_counters_name(string instance, int? id) => GpuCounters.ProcessOf(instance).Should().Be(id);

    // The real counters: a PC without them (a build server) answers null, one with them a list. Nothing is thrown.
    [Fact]
    public void Windows_can_be_asked_for_its_counters() => FluentActions.Invoking(GpuCounters.Read).Should().NotThrow();
}
