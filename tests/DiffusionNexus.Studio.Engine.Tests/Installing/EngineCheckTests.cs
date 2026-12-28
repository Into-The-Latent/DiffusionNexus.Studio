using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

public sealed class EngineCheckTests : IDisposable
{
    private const long Gigabyte = 1L << 30;
    private readonly EngineBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task A_PC_that_can_do_it_gets_an_offer_with_all_sizes()
    {
        var offer = await _bench.Host.OfferAsync(null);

        offer.Problem.Should().BeNull();
        offer.Card.Card.Should().Be(FakeCards.Rtx5090);
        offer.Folder.Should().Be(_bench.Engine);
        offer.FreeBytes.Should().Be(105 * Gigabyte);
        offer.EngineBytes.Should().BeInRange(5 * Gigabyte, 6 * Gigabyte);
        (offer.ModelBytes, offer.ModelIsAt, offer.ModelName).Should().Be((FakeModel.Size, null, "Qwen3-VL-8B.Q8_0"));
        (offer.NeedsGit, offer.NeedsVcRuntime).Should().Be((false, false));
        Directory.Exists(_bench.Engine).Should().BeFalse("asking changes nothing");
    }

    [Fact]
    public async Task What_else_gets_installed_is_said()
    {
        (_bench.Sdk.HasGit, _bench.Sdk.NeedsVcRuntime) = (false, true);

        var offer = await _bench.Host.OfferAsync(null);

        (offer.NeedsGit, offer.NeedsVcRuntime, offer.Problem).Should().Be((true, true, null));
    }

    [Fact]
    public async Task A_model_that_is_there_is_not_counted()
    {
        _bench.Model.There = new(@"D:\Models\Captioning\a.gguf", @"D:\Models\Captioning\b.gguf");
        _bench.Space.Answer = _ => 10 * Gigabyte;

        var offer = await _bench.Host.OfferAsync(null);

        (offer.ModelBytes, offer.ModelIsAt, offer.Problem).Should().Be((0, @"D:\Models\Captioning", null));
    }

    [Fact]
    public async Task A_card_that_is_not_enough_is_the_problem()
    {
        _bench.Cards.Answer = new([FakeCards.Rtx5090 with { MemoryBytes = 6 * Gigabyte }], [], false);

        var offer = await _bench.Host.OfferAsync(null);

        offer.Card.Fits.Should().BeFalse();
        offer.Problem.Should().Be(offer.Card.Problem);
        _bench.Log.Line("This PC cannot run the engine (the card has 6 GB, 8 GB are needed)").Detail.Should().Contain("RTX 5090").And.Contain("617.14");
    }

    [Fact]
    public async Task A_Studio_without_the_entry_says_so()
    {
        _bench.Sdk.Entry = null;

        (await _bench.Host.OfferAsync(null)).Problem.Should().Be("This Studio brought no engine along.");
    }

    [Fact]
    public async Task What_the_model_cannot_do_is_the_problem()
    {
        _bench.Model.Problem = "The caption model cannot be fetched now. Hugging Face could not be reached.";

        (await _bench.Host.OfferAsync(null)).Problem.Should().Be(_bench.Model.Problem);
    }

    [Theory]
    [InlineData(20, 5, null)]
    [InlineData(14, 5, "There is not enough space on {0}. 14.1 GB are needed, 14.0 GB are free.")]
    [InlineData(20, 3, "There is not enough space on C:. 4.0 GB are needed there for what Python downloads first, 3.0 GB are free.")]
    public async Task Each_drive_has_to_have_its_share(int engineDrive, int windows, string? problem)
    {
        _bench.Space.Answer = f => (f.StartsWith(@"C:\Windows-Test", StringComparison.Ordinal) ? windows : engineDrive) * Gigabyte;
        var folder = @"Q:\DiffusionNexusEngine";

        (await _bench.Host.OfferAsync(folder)).Problem.Should().Be(problem is null ? null : string.Format(problem, "Q:"));
    }

    [Fact]
    public async Task One_drive_for_both_has_to_have_the_sum()
    {
        _bench.Space.Answer = _ => 16 * Gigabyte;

        (await _bench.Host.OfferAsync(@"C:\DiffusionNexusEngine")).Problem.Should().Be("There is not enough space on C:. 18.1 GB are needed, 4.0 GB of them for what Python downloads first; 16.0 GB are free.");
    }

    [Fact]
    public async Task A_drive_that_cannot_be_asked_is_no_problem()
    {
        _bench.Space.Answer = _ => null;

        var offer = await _bench.Host.OfferAsync(null);

        (offer.FreeBytes, offer.Problem).Should().Be((null, null));
    }

    [Fact]
    public async Task A_folder_that_holds_something_gets_one_of_its_own_inside()
    {
        var mine = Path.GetDirectoryName(_bench.Folder.File(@"Mine\picture.png"))!;
        (await _bench.Host.OfferAsync(mine)).Folder.Should().Be(Path.Combine(mine, "DiffusionNexusEngine"));

        _bench.Folder.File(@"Mine\DiffusionNexusEngine\other.txt");
        (await _bench.Host.OfferAsync(mine)).Folder.Should().Be(Path.Combine(mine, "DiffusionNexusEngine2"));

        var empty = _bench.Folder.Folder("Empty");
        (await _bench.Host.OfferAsync(empty)).Folder.Should().Be(empty);
    }

    [Theory]
    [InlineData(@"Q:\", @"Q:\DiffusionNexusEngine")]
    [InlineData(@"Q:\Tools\", @"Q:\Tools")]
    public async Task A_drive_itself_is_never_the_folder(string chosen, string folder) =>
        (await _bench.Host.OfferAsync(chosen)).Folder.Should().Be(folder);

    // The SDK takes a folder of this name for ComfyUI's own and installs beside it.
    [Theory]
    [InlineData("ComfyUI")]
    [InlineData("comfyui")]
    public async Task An_empty_folder_named_ComfyUI_gets_one_of_its_own_inside(string name)
    {
        var chosen = _bench.Folder.Folder(name);

        (await _bench.Host.OfferAsync(chosen)).Folder.Should().Be(Path.Combine(chosen, "DiffusionNexusEngine"));
        (await _bench.Host.OfferAsync(Path.Combine(chosen, "Mine"))).Folder.Should().Be(Path.Combine(chosen, "Mine"));
    }

    [Fact]
    public async Task A_path_Pythons_packages_would_not_fit_in_is_refused()
    {
        var folder = @"Q:\" + new string('a', 100);

        (await _bench.Host.OfferAsync(folder)).Problem.Should().Be("The path of this folder is too long for Python's packages. Choose one with at most 90 characters.");
    }

    [Theory]
    [InlineData("engine")]
    [InlineData(@"\\nas\share\engine")]
    public async Task Only_a_folder_on_a_drive_of_this_PC_will_do(string folder) =>
        (await _bench.Host.OfferAsync(folder)).Problem.Should().Be("The engine needs a folder on a drive of this PC.");
}
