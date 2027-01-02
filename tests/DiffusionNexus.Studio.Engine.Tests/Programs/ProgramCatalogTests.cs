using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Engine.Programs;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Programs;

/// <summary>What Studio can install, and what it would mean on this PC (#190).</summary>
public sealed class ProgramCatalogTests : IDisposable
{
    private const long Gigabyte = 1L << 30;
    private readonly TempFolder _folder = new();
    private readonly FakeProgramSdk _sdk = new();
    private readonly FakeCards _cards = new();
    private readonly FakeSpace _space = new();

    public void Dispose() => _folder.Dispose();

    private ProgramCatalog Sut => new(_sdk, _cards, _space, @"C:\Windows-Test", () => _folder.At("Best"));

    private async Task<ProgramOffer> Offer(string? folder = null, Guid? id = null, params string[] beside) => (await Sut.OfferAsync(id ?? FakeProgramSdk.Toolkit, folder, beside, default))!;

    [Fact]
    public async Task The_list_has_each_program_with_what_it_is_for()
    {
        var list = await Sut.ListAsync(default);

        list.Select(p => (p.Id, p.Kind, p.Name)).Should().Equal(
            (FakeProgramSdk.Toolkit, InstallationKind.AiToolkit, "AI-Toolkit"), (FakeProgramSdk.Comfy, InstallationKind.ComfyUi, "ComfyUI"), (FakeProgramSdk.Classic, InstallationKind.Automatic1111, "Automatic1111"));
        list.Should().OnlyContain(p => p.About.Length > 0 && p.Bytes > 5 * Gigabyte);
    }

    [Fact]
    public void Every_kind_of_the_SDK_Studio_installs_has_its_row()
    {
        foreach (var type in Enum.GetValues<RepositoryType>().Where(t => t != RepositoryType.None))
        {
            var kind = ProgramKind.Of(type);
            kind.Should().NotBeNull($"{type} can be installed");
            kind!.FolderName.Should().NotBeEquivalentTo(kind.Repository, "the SDK strips the repository's own name from a path, and would install one folder higher");
        }

        ProgramKind.Of(RepositoryType.None).Should().BeNull();
    }

    [Fact]
    public async Task The_folder_of_one_that_waits_is_not_proposed_again_though_it_is_not_there_yet()
    {
        _folder.File(@"AI\x");
        var waits = _folder.At("AI", "Toolkit");
        (await Offer(null, null, waits)).Folder.Should().Be(_folder.At("AI", "Toolkit-2"));
        (await Offer(waits.ToUpperInvariant(), null, waits)).Folder.Should().BeEquivalentTo(_folder.At("AI", "Toolkit-2"), "never into the folder of another one");
    }

    [Fact]
    public async Task A_program_nobody_knows_has_no_offer() => (await Sut.OfferAsync(Guid.NewGuid(), null, [], default)).Should().BeNull();

    [Fact]
    public async Task Without_a_wish_it_goes_to_the_best_drive()
    {
        var offer = await Offer();

        (offer.Folder, offer.GoesTo, offer.Problem).Should().Be((_folder.At("Best", "Toolkit"), _folder.At("Best", "Toolkit", "AI-Toolkit"), null));
        Directory.Exists(offer.Folder).Should().BeFalse("asking changes nothing");
    }

    [Fact]
    public async Task It_goes_beside_the_newest_program_whose_place_is_there()
    {
        _folder.Folder(@"Programs\Forge");

        (await Offer(null, null, _folder.At("gone", "ComfyUI"), _folder.At("Programs", "Forge"))).Folder.Should().Be(_folder.At("Programs", "Toolkit"));
    }

    // "E:\AI\Toolkit\AI-Toolkit" was added by its inner folder: its start scripts and its Python lie one up, and that is not the place for another program.
    [Fact]
    public async Task Never_into_the_home_of_another_program()
    {
        _folder.Folder(@"Programs\Trainer\AI-Toolkit");
        _folder.File(@"Programs\Trainer\Start-AI-Toolkit.bat");

        (await Offer(null, FakeProgramSdk.Comfy, _folder.At("Programs", "Trainer", "AI-Toolkit"))).Folder.Should().Be(_folder.At("Programs", "Comfy"));
    }

    [Fact]
    public async Task An_empty_folder_or_a_new_one_is_taken_as_it_is()
    {
        _folder.Folder("empty");

        (await Offer(_folder.At("empty"))).Folder.Should().Be(_folder.At("empty"));
        (await Offer($" {_folder.At("new")}\\ ")).Folder.Should().Be(_folder.At("new"));
    }

    [Fact]
    public async Task One_that_holds_something_gets_a_new_one_inside()
    {
        _folder.File(@"AI\notes.txt");
        (await Offer(_folder.At("AI"))).Folder.Should().Be(_folder.At("AI", "Toolkit"));

        _folder.File(@"AI\Toolkit\x");
        (await Offer(_folder.At("AI"))).Folder.Should().Be(_folder.At("AI", "Toolkit-2"));

        // Also one that is being deleted, or a file of that name.
        _folder.File(@"AI\Toolkit-2");
        (await Offer(_folder.At("AI"))).Folder.Should().Be(_folder.At("AI", "Toolkit-3"));
    }

    [Theory]
    [InlineData("AI-Toolkit")]
    [InlineData("ai-toolkit")]
    public async Task A_folder_with_the_repositorys_own_name_gets_one_inside(string name) =>
        (await Offer(_folder.At(name))).Folder.Should().Be(_folder.At(name, "Toolkit"));

    [Fact]
    public async Task A_folder_that_is_a_program_gets_its_neighbour()
    {
        _folder.File(@"AI\ComfyUI\comfy\x.py");

        (await Offer(_folder.At("AI", "ComfyUI"))).Folder.Should().Be(_folder.At("AI", "Toolkit"));
    }

    [Fact]
    public async Task A_drive_itself_gets_a_folder() => (await Offer(@"C:\")).Folder.Should().Be(@"C:\Toolkit");

    [Theory]
    [InlineData(@"\\server\share\x")]
    [InlineData("relative")]
    [InlineData("")]
    [InlineData(@"Q|:\x")]
    public async Task What_is_no_folder_of_a_drive_is_the_problem(string folder) => (await Offer(folder)).Problem.Should().Be(ProgramCatalog.NotAFolder);

    [Fact]
    public async Task A_path_that_is_too_long_for_Python_is_the_problem() =>
        (await Offer($@"C:\{new string('x', 90)}")).Problem.Should().StartWith("The path of this folder is too long");

    [Fact]
    public async Task Both_drives_need_their_space()
    {
        var bytes = (await Offer()).Program.Bytes;
        _space.Answer = f => f.StartsWith(_folder.Path, StringComparison.OrdinalIgnoreCase) ? bytes - 1 : 100 * Gigabyte;
        (await Offer()).Problem.Should().StartWith("There is not enough space on");

        _space.Answer = _ => null;
        (await Offer()).Problem.Should().BeNull("Windows does not say");
    }

    [Fact]
    public async Task What_Windows_gets_is_named_and_only_what_is_missing()
    {
        (await Offer()).AlsoInstalls.Should().BeEmpty();

        (_sdk.HasGit, _sdk.HasNode, _sdk.NeedsVcRuntime, _sdk.HasPython) = (false, false, true, false);
        (await Offer()).AlsoInstalls.Should().Equal("Git", "Node.js", "Microsoft's Visual C++ runtime");
        (await Offer(null, FakeProgramSdk.Comfy)).AlsoInstalls.Should().Equal("Git", "Microsoft's Visual C++ runtime");
        (await Offer(null, FakeProgramSdk.Classic)).AlsoInstalls.Should().Equal("Git", "Python 3.10");
    }

    [Fact]
    public async Task Without_an_NVIDIA_card_ComfyUI_asks_and_the_others_warn()
    {
        _cards.Answer = new([], ["AMD Radeon"], false);

        var toolkit = await Offer();
        (toolkit.AsksForProcessor, toolkit.Problem).Should().Be((false, null));
        toolkit.CardWarning.Should().Be("This PC has no NVIDIA graphics card. AI-Toolkit needs one: it can be installed, but it will hardly work.");

        var comfy = await Offer(null, FakeProgramSdk.Comfy);
        comfy.AsksForProcessor.Should().BeTrue();
        comfy.CardWarning.Should().Be("This PC has no NVIDIA graphics card. ComfyUI can work with the processor alone, which is very slow.");
    }

    [Fact]
    public async Task A_card_whose_driver_does_not_answer_is_not_called_missing()
    {
        _cards.Answer = new([], [], DriverMissing: true);
        (await Offer()).CardWarning.Should().Be("The driver of the NVIDIA graphics card does not answer. Install NVIDIA's driver first, or AI-Toolkit will not work.");
    }

    [Fact]
    public async Task A_card_that_is_too_old_for_its_PyTorch_is_said()
    {
        _cards.Answer = new([FakeCards.Rtx5090 with { Name = "GTX 1080", Compute = new Version(6, 1) }], [], false);

        (await Offer(null, FakeProgramSdk.Comfy)).CardWarning.Should().Be("The GTX 1080 is too old for the PyTorch that ComfyUI gets. It can work with the processor alone, which is very slow.");
        (await Offer()).CardWarning.Should().BeNull("its PyTorch is for CUDA 12.8");
    }

    [Fact]
    public async Task An_old_driver_is_said()
    {
        _cards.Answer = new([FakeCards.Rtx5090 with { Driver = "566.03" }], [], false);

        var offer = await Offer(null, FakeProgramSdk.Comfy);
        offer.CardWarning.Should().Be("The graphics card's driver (566.03) is too old for the PyTorch that ComfyUI gets. Install driver 580 or newer before you start it.");
        offer.AsksForProcessor.Should().BeFalse();
    }

    // ---------- folders that cannot work (review round 1) ----------

    // Whoever deletes ComfyUI would delete the new program with it.
    [Theory]
    [InlineData(@"AI\ComfyUI\models")]
    [InlineData(@"AI\ComfyUI\new\deep")]
    public async Task Never_into_a_folder_of_another_program(string inside)
    {
        _folder.File(@"AI\ComfyUI\comfy\x.py");
        _folder.File(@"AI\ComfyUI\models\x.txt");
        (await Offer(_folder.At(inside.Split('\\')))).Folder.Should().Be(_folder.At("AI", "Toolkit"));
    }

    [Fact]
    public async Task A_drive_that_is_not_there_is_the_problem()
    {
        var letter = "QRSTUVWXYZ".First(l => !Directory.Exists($@"{l}:\"));
        (await Offer($@"{letter}:\AI")).Problem.Should().Be($"There is no drive {letter}: right now. Choose a folder on another one.");
    }

    [Fact]
    public async Task A_file_on_the_way_is_the_problem()
    {
        _folder.File(@"AI\notes.txt");
        (await Offer(_folder.At("AI", "notes.txt", "x"))).Problem.Should().Be($"{_folder.At("AI", "notes.txt")} is a file. Choose a folder.");
    }

    [Fact]
    public async Task What_Windows_protects_is_the_problem()
    {
        foreach (var folder in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AI"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "AI"), @"C:\System Volume Information\AI" })
            (await Offer(folder)).Problem.Should().StartWith("Windows protects this folder", folder);
    }

    [Theory]
    [InlineData(@"C:\con")]
    [InlineData(@"C:\AI\nul.txt\x")]
    [InlineData("C:\\AI\tTools")]
    public async Task What_Windows_does_not_take_as_a_name_is_the_problem(string folder) => (await Offer(folder)).Problem.Should().Be(ProgramCatalog.NotAFolder);

    // Whoever removes the engine would delete the program with it.
    [Theory]
    [InlineData("Engine")]
    [InlineData(@"Engine\ComfyUI\models\mine")]
    public async Task Never_into_Studios_own_engine(string inside)
    {
        _folder.File($@"AI\Engine\{DiffusionNexus.Studio.Engine.Installing.EngineNote.FileName}");
        (await Offer(_folder.At(["AI", .. inside.Split('\\')]))).Folder.Should().Be(_folder.At("AI", "Toolkit"));
    }

    // Its removal would take the link alone, and say that all is gone.
    [Fact]
    public async Task A_link_is_the_problem()
    {
        _folder.Folder("real");
        await Links.MakeAsync(_folder.At("link"), _folder.At("real"));
        (await Offer(_folder.At("link"))).Problem.Should().Be($"This folder is a link. Choose the folder it leads to: {_folder.At("real")}");
        (await Offer(_folder.At("link", "x"))).Problem.Should().BeNull();
    }
}
