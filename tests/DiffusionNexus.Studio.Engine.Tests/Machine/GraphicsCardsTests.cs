using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Machine;

/// <summary>What nvidia-smi and Windows say about the graphics card, and what follows from it ("Which cards" in the design).</summary>
public sealed class GraphicsCardsTests
{
    private readonly FakePrograms _programs = new();
    private readonly List<DisplayAdapter> _adapters = [];

    private GraphicsCards Cards() => new(_programs, () => _adapters);

    [Fact]
    public async Task Look_reads_every_card()
    {
        _programs.Answer = _ => FakePrograms.Says("0, NVIDIA GeForce RTX 5090, 32607, 591.44, 12.0\r\n1, NVIDIA RTX A2000, Laptop, 4096, 591.44, 8.6\r\n");

        var answer = await Cards().LookAsync(CancellationToken.None);

        answer.Nvidia.Should().Equal(
            new GraphicsCard(0, "NVIDIA GeForce RTX 5090", 32607L << 20, "591.44", new Version(12, 0)),
            new GraphicsCard(1, "NVIDIA RTX A2000, Laptop", 4096L << 20, "591.44", new Version(8, 6)));
        answer.DriverMissing.Should().BeFalse();
        var run = _programs.Runs.Should().ContainSingle().Subject;
        run.Arguments.Should().Be("--query-gpu=index,name,memory.total,driver_version,compute_cap --format=csv,noheader,nounits");
        run.Timeout.Should().Be(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("NVIDIA-SMI has failed because it couldn't communicate with the NVIDIA driver.", 9)]
    [InlineData("0, NVIDIA GeForce RTX 5090, [N/A], 591.44, 12.0", 0)]
    [InlineData("nonsense", 0)]
    public async Task Look_without_a_usable_answer_asks_windows(string output, int exitCode)
    {
        _programs.Answer = _ => FakePrograms.Says(output, exitCode);
        _adapters.Add(new DisplayAdapter("Microsoft Basic Display Adapter", @"PCI\VEN_10DE&DEV_2684&SUBSYS_1"));

        var answer = await Cards().LookAsync(CancellationToken.None);

        answer.Nvidia.Should().BeEmpty();
        answer.DriverMissing.Should().BeTrue();
    }

    [Fact]
    public async Task Look_without_nvidia_names_the_other_cards()
    {
        _adapters.Add(new DisplayAdapter("AMD Radeon RX 7900 XT", @"PCI\VEN_1002&DEV_744C"));
        _adapters.Add(new DisplayAdapter("AMD Radeon RX 7900 XT", @"PCI\VEN_1002&DEV_744C"));

        var answer = await Cards().LookAsync(CancellationToken.None);

        answer.Should().BeEquivalentTo(new CardAnswer([], ["AMD Radeon RX 7900 XT"], DriverMissing: false));
    }

    private static CardVerdict Verdict(int mebibytes = 24564, string driver = "591.44", string compute = "8.9") =>
        CardVerdict.Of(new CardAnswer([new GraphicsCard(0, "NVIDIA GeForce X", (long)mebibytes << 20, driver, Version.Parse(compute))], [], false));

    [Theory]
    [InlineData(8188, "580.00", "7.5")]
    [InlineData(8151, "580.10", "8.9")]
    [InlineData(32607, "591.44", "12.0")]
    public void A_card_that_is_just_enough_fits(int mebibytes, string driver, string compute)
    {
        var verdict = Verdict(mebibytes, driver, compute);

        (verdict.Problem, verdict.ProblemInShort).Should().Be((null, null));
        verdict.Fits.Should().BeTrue();
    }

    [Theory]
    [InlineData(24564, "591.44", "7.0", "*GeForce X is too old*", "the card is too old")]
    [InlineData(24564, "591.44", "6.1", "*GeForce X is too old*", "the card is too old")]
    [InlineData(6144, "591.44", "8.6", "*has 6 GB*8 GB*", "the card has 6 GB, 8 GB are needed")]
    [InlineData(24564, "579.99", "8.9", "*driver*579.99*580*", "the driver is 579.99, 580 is needed")]
    // The card itself comes first: a new driver would not help an old card.
    [InlineData(4096, "461.92", "6.1", "*GeForce X is too old*", "the card is too old")]
    public void A_card_that_is_not_enough_says_why(int mebibytes, string driver, string compute, string sentence, string inShort)
    {
        var verdict = Verdict(mebibytes, driver, compute);

        verdict.Problem.Should().Match(sentence);
        verdict.ProblemInShort.Should().Be(inShort);
        verdict.Fits.Should().BeFalse();
        verdict.Card!.Name.Should().Be("NVIDIA GeForce X", "the dialog shows the card also when it does not fit");
    }

    [Fact]
    public void Without_a_card_the_sentence_names_what_there_is()
    {
        CardVerdict.Of(new CardAnswer([], ["AMD Radeon RX 7900 XT"], false)).Problem.Should().Contain("AMD Radeon RX 7900 XT").And.Contain("NVIDIA");
        CardVerdict.Of(new CardAnswer([], [], false)).Problem.Should().Contain("no NVIDIA graphics card");
        CardVerdict.Of(new CardAnswer([], [], true)).Problem.Should().Contain("driver");
        CardVerdict.Of(new CardAnswer([], ["AMD Radeon RX 7900 XT"], false)).ProblemInShort.Should().Be("no NVIDIA card");
        CardVerdict.Of(new CardAnswer([], [], true)).ProblemInShort.Should().Be("the driver of the card does not answer");
    }

    [Fact]
    public void Of_several_cards_it_is_the_largest_one_that_fits()
    {
        GraphicsCard Card(int index, int gigabytes, string compute) => new(index, $"Card {index}", (long)gigabytes << 30, "591.44", Version.Parse(compute));

        CardVerdict.Of(new CardAnswer([Card(0, 8, "8.6"), Card(1, 24, "8.9"), Card(2, 12, "8.9")], [], false)).Card!.Index.Should().Be(1);
        CardVerdict.Of(new CardAnswer([Card(0, 12, "8.6"), Card(1, 24, "6.1")], [], false)).Card!.Index.Should().Be(0, "the larger one is too old");
        CardVerdict.Of(new CardAnswer([Card(0, 4, "8.6"), Card(1, 6, "8.6")], [], false)).Card!.Index.Should().Be(1);
    }

    [Theory]
    [InlineData(8151, 8)]
    [InlineData(11264, 11)]
    [InlineData(12282, 12)]
    [InlineData(24564, 24)]
    public void Gigabytes_are_the_ones_on_the_box(int mebibytes, int gigabytes) =>
        new GraphicsCard(0, "", (long)mebibytes << 20, "", new Version(8, 9)).Gigabytes.Should().Be(gigabytes);

    // Windows is asked for real: whatever it answers, nothing is thrown.
    [Fact]
    public void Windows_can_be_asked_for_its_adapters() => FluentActions.Invoking(DisplayAdapters.Read).Should().NotThrow();
}
