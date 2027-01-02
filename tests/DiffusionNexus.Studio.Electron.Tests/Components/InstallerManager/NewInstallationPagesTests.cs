using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;

/// <summary>The two pages that install a program (#190): which one, and its settings.</summary>
public sealed class NewInstallationPagesTests : InstallationsContext
{
    private string Target => Path.Combine(Root, "new");

    public NewInstallationPagesTests() => Catalog.Folder = f => f ?? Target;

    private IRenderedComponent<InstallSettingsPage> Settings(Guid? id = null) => Render<InstallSettingsPage>(p => p.Add(c => c.Id, id ?? FakeProgramCatalog.Toolkit.Id));

    private static IElement Go(IRenderedComponent<InstallSettingsPage> cut) => cut.Find(".ni-go");

    // ---------- which one ----------

    [Fact]
    public async Task Every_program_is_a_tile_that_says_what_it_is_and_whether_one_is_here()
    {
        await AddComfy();
        await AddComfy("Second");
        var cut = Render<NewInstallationPage>();
        cut.WaitForAssertion(() => cut.FindAll(".ni-have").Select(h => h.TextContent).Should().Equal("", "You have 2"));
        var tile = cut.Find(".ni-tile");
        tile.GetAttribute("href").Should().Be($"installer-manager/new/{FakeProgramCatalog.Toolkit.Id}");
        tile.TextContent.Should().Contain("AI-Toolkit").And.Contain("Trains LoRAs");
        tile.GetAttribute("title").Should().Contain("nothing is installed yet");
    }

    [Fact]
    public void Without_a_list_it_says_so()
    {
        Catalog.All.Clear();
        Render<NewInstallationPage>().WaitForElement(".im-empty").TextContent.Should().Contain("could not be read");
    }

    // ---------- its settings ----------

    [Fact]
    public async Task Everything_is_filled_in_and_a_click_begins_it()
    {
        var cut = Settings();
        cut.WaitForElement(".ni-name").GetAttribute("value").Should().Be("AI-Toolkit");
        cut.Find("#ni-folder").GetAttribute("value").Should().Be(Target);
        cut.Find(".ni-hint").TextContent.Should().Be($"It goes to {Path.Combine(Target, "AI-Toolkit")}, which is made for it.");
        cut.Find(".ni-sum").TextContent.Should().Contain("about 10.0 GB").And.Contain("812.0 GB").And.Contain("is here already");
        cut.Find(".ni-training input").HasAttribute("checked").Should().BeTrue("there is none for training yet");
        Go(cut).HasAttribute("disabled").Should().BeFalse();

        cut.Find(".ni-name").Input("My trainer");
        await cut.InvokeAsync(() => Go(cut).ClickAsync(new()));

        var row = Sut.Current.Rows.Should().ContainSingle().Which;
        (row.Installation.Name, row.Installation.Folder, row.Installation.IsForTraining).Should().Be(("My trainer", Target, true));
        Panel.Program.Should().Be(row.Installation.Id, "what it does is seen at once");
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/installer-manager");
    }

    [Fact]
    public async Task One_that_is_here_is_named_and_the_new_one_gets_another_name()
    {
        await AddToolkit("AI-Toolkit");
        var cut = Settings();
        cut.WaitForElement(".ni-name").GetAttribute("value").Should().Be("AI-Toolkit 2");
        cut.Find(".ni-note").TextContent.Should().Contain($"AI-Toolkit in {Path.Combine(Root, "AI-Toolkit")}").And.Contain("Only one can run at a time");
        cut.Find(".ni-training input").HasAttribute("checked").Should().BeFalse();
        Catalog.Asked.Single().Beside.Should().Equal(Path.Combine(Root, "AI-Toolkit"));
    }

    // One that holds something gets a new folder in it, and the box has to say that.
    [Fact]
    public async Task Another_folder_is_looked_at_and_the_box_shows_what_comes_of_it()
    {
        var cut = Settings();
        cut.WaitForElement("#ni-folder");
        Catalog.Folder = f => Path.Combine(f!, "Toolkit");
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Catalog.Until = until.Task;
        var change = cut.InvokeAsync(() => cut.Find("#ni-folder").ChangeAsync(new() { Value = @"D:\Full" }));
        Go(cut).HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ni-hint").TextContent.Should().Be("Looking at the folder…");

        until.SetResult();
        await change;
        cut.Find("#ni-folder").GetAttribute("value").Should().Be(@"D:\Full\Toolkit");
        cut.Find(".ni-sum").TextContent.Should().Contain("Free on D:");

        Desktop.PickedFolder = @"D:\Other";
        await Click(cut, "Browse…");
        cut.Find("#ni-folder").GetAttribute("value").Should().Be(@"D:\Other\Toolkit");
    }

    [Fact]
    public void What_is_in_the_way_is_said_beside_the_button()
    {
        Catalog.But = o => o with { Problem = "There is not enough space on E:.", AlsoInstalls = ["Node.js"] };
        var cut = Settings();
        cut.WaitForElement(".ni-go").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ni-why").TextContent.Should().Be("There is not enough space on E:.");
        cut.Find(".ni-sum").TextContent.Should().Contain("Node.js is missing.").And.NotContain("here already");
    }

    [Fact]
    public async Task For_the_processor_alone_the_user_has_to_say_so()
    {
        Catalog.But = o => o with { CardWarning = "This PC has no NVIDIA graphics card.", AsksForProcessor = true };
        var cut = Settings(FakeProgramCatalog.Comfy.Id);
        cut.WaitForElement(".ni-go").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll(".ni-training").Should().BeEmpty();

        cut.Find(".ni-processor input").Change(true);
        await cut.InvokeAsync(() => Go(cut).ClickAsync(new()));
        await Wait.Until(() => Installing.Runs.Count == 1, "the installation");
        Installing.Last.Order.IsForProcessor.Should().BeTrue();
    }

    [Fact]
    public async Task What_cannot_be_begun_says_why_and_can_be_tried_again()
    {
        await AddToolkit();
        Catalog.Folder = _ => Path.Combine(Root, "Trainer");
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        await cut.InvokeAsync(() => Go(cut).ClickAsync(new()));
        cut.Find(".ni-why").TextContent.Should().Contain("belongs to “Trainer”");
        Go(cut).HasAttribute("disabled").Should().BeFalse();
        Installing.Runs.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, "Studio cannot install this program.")]
    [InlineData(false, "Studio could not find out what it needs. The Console shows why.")]
    public void One_Studio_cannot_install_says_so(bool isUnknown, string text)
    {
        if (!isUnknown) Catalog.Error = new InvalidOperationException("no catalog");
        Settings(isUnknown ? Guid.NewGuid() : null).WaitForElement(".im-empty").TextContent.Should().Be(text);
    }

    [Fact]
    public void Every_choice_says_what_it_is()
    {
        Catalog.But = o => o with { CardWarning = "No card.", AsksForProcessor = true };
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        cut.FindAll("button, input:not([type=checkbox]), label:has([type=checkbox])").Should().OnlyContain(e => !string.IsNullOrEmpty(e.GetAttribute("title")));
    }

    // ---------- the cards ----------

    private async Task<(IRenderedComponent<InstallationsPage> Cut, string Id)> Card()
    {
        var id = await Sut.InstallAsync(new InstallDraft(FakeProgramCatalog.Comfy.Id, InstallationKind.ComfyUi, "New one", Target));
        await Wait.Until(() => Sut.Current.Rows[0].Installing?.Step is not null, "its first step");
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-card");
        return (cut, id);
    }

    private static string Said(IRenderedComponent<InstallationsPage> cut) => cut.Find(".in-said").TextContent.Trim();

    [Fact]
    public async Task A_card_says_how_its_installation_goes_and_can_be_stopped()
    {
        var (cut, id) = await Card();
        Said(cut).Should().StartWith("Installing").And.Contain("Getting the program · step 1 of 8");
        cut.Find(".in-goon").TextContent.Should().Contain("Leaving this page stops nothing.");
        cut.FindAll(".in-restart, .in-update").Should().BeEmpty();
        cut.FindAll("[aria-label^='Settings of']").Should().BeEmpty();
        await Click(cut, "Console");
        Panel.Program.Should().Be(id);

        await Click(cut, "Stop");
        cut.WaitForAssertion(() => Said(cut).Should().Be("Not finished The installation was stopped."));
        cut.Find(".in-card").ClassList.Should().Contain("bad");
    }

    [Fact]
    public async Task Try_again_asks_only_when_somebody_has_used_it()
    {
        var (cut, _) = await Card();
        Installing.Last.Fail("Installing PyTorch did not work.");
        cut.WaitForAssertion(() => Said(cut).Should().Be("Not finished Installing PyTorch did not work."));

        Installing.Newer = [@"models\mine.safetensors"];
        await Click(cut, "Try again");
        cut.Find(".dlg-body").TextContent.Should().Contain("1 file in it is newer").And.Contain(@"models\mine.safetensors").And.Contain(Target);
        await Click(cut, "Cancel");
        Installing.Runs.Should().HaveCount(1);

        await Click(cut, "Try again");
        await Click(cut, "Delete and try again");
        cut.WaitForAssertion(() => Said(cut).Should().StartWith("Installing"));
        await Wait.Until(() => Installing.Runs.Count == 2, "the second try");
        Installing.Removed.Should().ContainSingle();
    }

    [Fact]
    public async Task What_is_there_is_removed_after_a_question_that_says_how_much_it_is()
    {
        var (cut, _) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        await Click(cut, "Remove what is there…");
        cut.Find(".dlg-body").TextContent.Should().Contain("1.4 GB").And.Contain(Target).And.Contain("for good");
        await Click(cut, "Delete");
        cut.WaitForAssertion(() => cut.FindAll(".in-card").Should().BeEmpty());
        Directory.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task One_that_is_ready_says_so_until_it_is_started()
    {
        var (cut, _) = await Card();
        Installing.Last.Finish();
        cut.WaitForAssertion(() => Said(cut).Should().Be("Ready"));
        cut.Find(".in-link").GetAttribute("title").Should().Be("What its installation wrote");
        await Click(cut, "Launch");
        cut.WaitForAssertion(() => Said(cut).Should().NotContain("Ready"));
    }
}
