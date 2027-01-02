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

    private Task Install(IRenderedComponent<InstallSettingsPage> cut)
    {
        Clock.Advance(TimeSpan.FromMilliseconds(500));
        return Go(cut).ClickAsync(new());
    }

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
        await cut.InvokeAsync(() => Install(cut));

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
        cut.WaitForAssertion(() => Go(cut).HasAttribute("disabled").Should().BeTrue());
        cut.Find(".ni-looking").TextContent.Should().Be("Looking at the folder…");
        cut.Find(".ni-goes").GetAttribute("aria-hidden").Should().Be("true", "it keeps its height and is not seen");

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
        await cut.InvokeAsync(() => Install(cut));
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
        await cut.InvokeAsync(() => Install(cut));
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
        cut.Find(".dlg-body").TextContent.Should().Contain("1 thing in it may be yours").And.Contain(@"models\mine.safetensors").And.Contain(Target);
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

    // ---------- review round 1 ----------

    private TaskCompletionSource Hold()
    {
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Catalog.Until = until.Task;
        return until;
    }

    private static Task Type(IRenderedComponent<InstallSettingsPage> cut, string folder) => cut.InvokeAsync(() => cut.Find("#ni-folder").ChangeAsync(new() { Value = folder }));

    // The box says one folder, and the offer is of another one.
    [Fact]
    public async Task After_a_look_that_failed_nothing_is_installed_into_the_folder_before()
    {
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        Catalog.Error = new PathTooLongException();
        await Type(cut, @"D:\TooLong");
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.Find("#ni-folder").GetAttribute("value").Should().Be(@"D:\TooLong");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ni-why").TextContent.Should().Be("Studio could not find out what it needs. The Console shows why.");
        cut.Find(".ni-hint").TextContent.Should().BeEmpty();
        cut.FindAll(".ni-sum dd").Select(d => d.TextContent).Should().Equal(["about 10.0 GB", "–"], "what is free is that of the other drive, and the button keeps its place");

        Catalog.Error = null;
        await Type(cut, @"D:\Good");
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task The_answer_about_an_older_folder_counts_for_nothing()
    {
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        var first = Hold();
        var older = Type(cut, @"D:\First");
        Catalog.Until = Task.CompletedTask;
        await Type(cut, @"D:\Second");
        first.SetResult();
        await older;
        cut.Find("#ni-folder").GetAttribute("value").Should().Be(@"D:\Second");
        cut.Find(".ni-hint").TextContent.Should().Contain(@"D:\Second\AI-Toolkit");
    }

    [Fact]
    public async Task A_click_that_comes_with_the_look_or_right_after_it_installs_nothing()
    {
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        var until = Hold();
        var look = Type(cut, Path.Combine(Root, "typed"));
        await cut.InvokeAsync(() => Install(cut));
        until.SetResult();
        await look;
        await cut.InvokeAsync(() => Go(cut).ClickAsync(new()));
        Sut.Current.Rows.Should().BeEmpty("nobody has seen yet where it goes");

        Clock.Advance(TimeSpan.FromSeconds(1));
        await cut.InvokeAsync(() => Install(cut));
        Sut.Current.Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task Whoever_has_left_the_page_stays_where_he_is()
    {
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        Services.GetRequiredService<NavigationManager>().NavigateTo("gallery");
        await cut.InvokeAsync(() =>
        {
            var click = Install(cut);
            cut.Instance.Dispose();
            return click;
        });
        await Wait.Until(() => Sut.Current.Rows.Count == 1, "the installation, which goes on all the same");
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/gallery");
        Panel.Program.Should().BeNull();
    }

    [Fact]
    public async Task One_that_is_only_being_installed_is_not_called_here()
    {
        await Sut.InstallAsync(new InstallDraft(FakeProgramCatalog.Toolkit.Id, InstallationKind.AiToolkit, "Coming", Path.Combine(Root, "coming")));
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        cut.FindAll(".ni-note").Should().BeEmpty();
        var all = Render<NewInstallationPage>();
        all.WaitForAssertion(() => all.FindAll(".ni-have")[0].TextContent.Should().BeEmpty());
    }

    [Fact]
    public async Task The_question_goes_when_its_program_is_at_work_again()
    {
        var (cut, id) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        await Click(cut, "Remove what is there…");
        cut.FindAll(".dlg-body").Should().ContainSingle();
        await Sut.TryAgainAsync(id);
        cut.WaitForAssertion(() => cut.FindAll(".dlg-body").Should().BeEmpty());
    }

    [Fact]
    public async Task While_Studio_looks_at_it_nothing_can_be_clicked_twice()
    {
        var (cut, id) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Installing.LookUntil = until.Task;
        var again = cut.InvokeAsync(() => Sut.TryAgainAsync(id));
        cut.WaitForAssertion(() => Said(cut).Should().Be("Checking Looking at what is there. Nothing is deleted yet."));
        cut.FindAll(".in-remove, .in-stop").Should().BeEmpty();
        cut.Find(".in-main").TextContent.Should().Be("Console");
        until.SetResult();
        await again;
    }

    [Fact]
    public async Task What_nobody_can_tell_is_said_and_not_taken_off()
    {
        var (cut, _) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        Installing.Unknown = @"Its drive is not there right now: X:\";
        await Click(cut, "Remove what is there…");
        cut.Find(".dlg-body").TextContent.Trim().Should().StartWith(Installing.Unknown).And.Contain("“Take it off the list, keep the files…”");
        Button(cut, "Delete").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public async Task A_question_that_was_cancelled_while_it_looked_does_not_come_back()
    {
        var (cut, _) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Installing.LookUntil = until.Task;
        var click = Click(cut, "Remove what is there…");
        cut.WaitForAssertion(() => cut.Find(".dlg-body").TextContent.Should().Contain("Looking at what is there…"));
        await Click(cut, "Cancel");
        until.SetResult();
        await click;
        cut.FindAll(".dlg-body").Should().BeEmpty();
    }

    // "Stop" has become "Remove what is there…" under the mouse.
    [Fact]
    public async Task A_click_right_after_its_end_does_nothing()
    {
        var (cut, _) = await Card();
        Clock.Advance(TimeSpan.FromSeconds(1));
        Installing.Last.Fail("no");
        cut.WaitForElement(".in-remove");
        await cut.InvokeAsync(() => cut.Find(".in-remove").ClickAsync(new()));
        cut.FindAll(".dlg-body").Should().BeEmpty();
        await Click(cut, "Remove what is there…");
        cut.FindAll(".dlg-body").Should().ContainSingle();
    }

    [Fact]
    public async Task One_that_is_only_missing_in_the_list_says_that()
    {
        var (cut, _) = await Card();
        Store.SaveError = new IOException("in use");
        Installing.Last.Finish();
        cut.WaitForAssertion(() => Said(cut).Should().StartWith("Not in the list It is installed, but the list could not be saved"));
        cut.FindAll(".in-remove").Should().BeEmpty("it is the user's");
        cut.Find(".in-main").GetAttribute("title").Should().Be("Puts it into the list. Nothing is installed again.");
    }

    [Fact]
    public async Task One_of_another_Studio_has_no_Stop()
    {
        var id = Guid.NewGuid().ToString("N");
        var notes = new PendingInstalls(Path.Combine(Root, "installing"));
        using var held = notes.Hold(id);
        notes.Write(new PendingInstall(id, "Theirs", InstallationKind.ComfyUi, FakeProgramCatalog.Comfy.Id, Target, false, false));
        await Sut.LookAsync();
        var cut = Render<InstallationsPage>();
        cut.WaitForAssertion(() => Said(cut).Should().Be("Installing Another Studio on this PC is at work on it."));
        cut.FindAll(".in-stop, .in-remove").Should().BeEmpty();
        cut.FindAll("[aria-label^='More about']").Should().BeEmpty("it has no folder yet");
    }

    [Fact]
    public async Task One_that_is_taken_away_says_so_and_has_no_buttons()
    {
        var (cut, _) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Installing.RemoveUntil = until.Task;
        await Click(cut, "Remove what is there…");
        var click = Click(cut, "Delete");
        cut.WaitForAssertion(() => Said(cut).Should().Be("Removing What its installation has left is being deleted."));
        cut.FindAll(".in-stop, .in-remove, .in-restart").Should().BeEmpty();
        until.SetResult();
        await click;
    }

    [Fact]
    public async Task The_menu_of_an_unfinished_one_opens_its_folder_and_can_keep_it()
    {
        var (cut, _) = await Card();
        await cut.InvokeAsync(() => cut.Find("[aria-label^='More about']").ClickAsync(new()));
        cut.FindAll("[role=menuitem]").Select(i => i.TextContent.Trim()).Should().Equal("Open folder");
        await cut.InvokeAsync(() => cut.Find(".pop-backdrop").ClickAsync(new()));

        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        await cut.InvokeAsync(() => cut.Find("[aria-label^='More about']").ClickAsync(new()));
        await Click(cut, "Take it off the list, keep the files…");
        cut.Find(".dlg-body").TextContent.Should().Contain("Nothing is deleted").And.Contain(Target);
        await Click(cut, "Take it off");
        cut.WaitForAssertion(() => cut.FindAll(".in-card").Should().BeEmpty());
        Directory.Exists(Target).Should().BeTrue();
    }

    // ---------- review round 2 ----------

    // "Console" has become "Try again" under the mouse, and that deletes.
    [Fact]
    public async Task A_click_right_after_a_stop_has_ended_does_nothing()
    {
        var (cut, id) = await Card();
        Installing.EndsOnStop = false;
        var stop = Click(cut, "Stop");
        cut.WaitForAssertion(() => Said(cut).Should().Be("Stopping A setup program of Windows is not cut off, so this can take a few minutes."));
        Clock.Advance(TimeSpan.FromMinutes(1));
        Installing.Last.Stop();
        await stop;
        cut.WaitForElement(".in-remove");
        await cut.InvokeAsync(() => Button(cut, "Try again").ClickAsync(new()));
        (Installing.Removed.Count, Installing.Runs.Count).Should().Be((0, 1));
        await Click(cut, "Try again");
        await Wait.Until(() => Installing.Runs.Count == 2, "the second try");
    }

    // The answer comes up by itself, where the mouse may be.
    [Fact]
    public async Task A_question_is_not_answered_before_anybody_could_read_it()
    {
        var (cut, _) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        Installing.Newer = [@"models\mine.safetensors"];
        foreach (var (ask, answer) in new[] { ("Remove what is there…", "Delete"), ("Try again", "Delete and try again") })
        {
            var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Installing.LookUntil = until.Task;
            var click = Click(cut, ask);
            Clock.Advance(TimeSpan.FromSeconds(5));
            until.SetResult();
            await click;
            await cut.InvokeAsync(() => Button(cut, answer).ClickAsync(new()));
            Installing.Tries.Should().Be(0);
            cut.FindAll(".dlg-body").Should().ContainSingle();
            await Click(cut, "Cancel");
        }
    }

    [Fact]
    public async Task What_came_while_the_question_was_open_is_asked_about_again()
    {
        var (cut, _) = await Card();
        var add = IdOf(cut, ".in-head a[href]");
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        await Click(cut, "Remove what is there…");
        cut.Find(".dlg-body").TextContent.Should().NotContain("may be yours");
        Installing.Newer = ["mine.txt"];
        await Click(cut, "Delete");
        cut.Find(".dlg-body").TextContent.Should().Contain("1 thing in it may be yours: mine.txt");
        Installing.Tries.Should().Be(0);
        await Click(cut, "Delete");
        cut.WaitForAssertion(() => cut.FindAll(".in-card").Should().BeEmpty());
        LastFocused().Should().Be(add, "the button that was clicked is gone, and its card too");
    }

    // The tile of the page before lies over the button.
    [Fact]
    public async Task The_second_click_on_a_tile_installs_nothing()
    {
        var cut = Settings();
        cut.WaitForElement(".ni-go");
        await cut.InvokeAsync(() => Go(cut).ClickAsync(new()));
        Sut.Current.Rows.Should().BeEmpty();
    }

    // "Install" on the page before lies over the cards.
    [Fact]
    public async Task The_second_click_on_Install_does_nothing_to_a_card()
    {
        await AddComfy();
        Clock.Advance(TimeSpan.FromSeconds(1));
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-card");
        await cut.InvokeAsync(() => Button(cut, "Launch").ClickAsync(new()));
        Programs.Starts.Should().BeEmpty();
        await Click(cut, "Launch");
        Programs.Starts.Should().ContainSingle();
    }

    [Fact]
    public async Task One_that_never_had_a_folder_is_only_taken_off_the_list()
    {
        Installing.WaitsFor = "Other";
        var id = await Sut.InstallAsync(new InstallDraft(FakeProgramCatalog.Comfy.Id, InstallationKind.ComfyUi, "New one", Target));
        await Wait.Until(() => Sut.Current.Rows[0].State == ProgramState.Waiting, "its turn");
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-card");
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove").TextContent.Should().Be("Take it off the list…");
        await Click(cut, "Take it off the list…");
        cut.Find(".dlg-body").TextContent.Trim().Should().Be("Nothing of it is on the disk. It only leaves the list.");
        await Click(cut, "Take it off");
        cut.WaitForAssertion(() => cut.FindAll(".in-card").Should().BeEmpty());
    }

    [Fact]
    public async Task One_that_looks_complete_says_so_and_names_no_files()
    {
        using (var before = Again())
        {
            await before.InstallAsync(new InstallDraft(FakeProgramCatalog.Comfy.Id, InstallationKind.ComfyUi, "New one", Target));
            await Wait.Until(() => before.Current.Rows[0].Installing?.Step is not null, "its first step");
            Installing.Last.Reports.Step(new DiffusionNexus.Studio.Engine.Programs.ProgramStep("Writing its start scripts", 8, 8));
            Folder("new", "run.bat", @"comfy\x");
            await before.EndInstallingAsync();
        }

        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-remove");
        await Click(cut, "Try again");
        cut.Find(".dlg-body").TextContent.Should().Contain("It looks complete.").And.Contain("keep the files…").And.NotContain("with these files");
    }

    [Fact]
    public async Task Every_question_goes_when_its_program_is_at_work_again()
    {
        var (cut, id) = await Card();
        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        Installing.Newer = ["mine.txt"];
        await Click(cut, "Try again");
        await Sut.TryAgainAsync(id, await Sut.LookAtLeftoverAsync(id));
        cut.WaitForAssertion(() => cut.FindAll(".dlg-body").Should().BeEmpty());

        await Click(cut, "Stop");
        cut.WaitForElement(".in-remove");
        await cut.InvokeAsync(() => cut.Find("[aria-label^='More about']").ClickAsync(new()));
        await Click(cut, "Take it off the list, keep the files…");
        cut.FindAll(".dlg-body").Should().ContainSingle();
        await Sut.TryAgainAsync(id, await Sut.LookAtLeftoverAsync(id));
        cut.WaitForAssertion(() => cut.FindAll(".dlg-body").Should().BeEmpty());
    }

    [Fact]
    public async Task A_finished_one_that_is_missing_in_the_list_cannot_be_given_up()
    {
        var (cut, _) = await Card();
        Store.SaveError = new IOException("in use");
        Installing.Last.Finish();
        cut.WaitForAssertion(() => Said(cut).Should().StartWith("Not in the list"));
        await cut.InvokeAsync(() => cut.Find("[aria-label^='More about']").ClickAsync(new()));
        cut.FindAll("[role=menuitem]").Select(i => i.TextContent.Trim()).Should().Equal("Open folder");
        ProgramWords.OfInstalling(Sut.Current.Rows[0] with { State = ProgramState.Checking }).Should().Be("It is being put into the list.", "nothing of it is ever deleted");
    }

    // An AI-Toolkit that runs is asked whether it trains; one that is being installed cannot.
    [Fact]
    public async Task An_AI_Toolkit_that_is_being_installed_is_stopped_at_once()
    {
        var id = await Sut.InstallAsync(new InstallDraft(FakeProgramCatalog.Toolkit.Id, InstallationKind.AiToolkit, "Trainer", Target));
        await Wait.Until(() => Sut.Current.Rows[0].Installing?.Step is not null, "its first step");
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-stop").GetAttribute("title").Should().Be("Ends the installation. You can try it again.");
        await Click(cut, "Stop");
        cut.WaitForAssertion(() => Said(cut).Should().Be("Not finished The installation was stopped."));
    }

    [Fact]
    public async Task Every_button_of_a_card_says_what_it_does()
    {
        var (cut, id) = await Card();
        Every();
        Installing.Last.Finish();
        cut.WaitForAssertion(() => Said(cut).Should().Be("Ready"));
        Every();
        await Click(cut, "Launch");
        cut.WaitForElement(".in-restart");
        Every();

        void Every() => cut.FindAll(".in-card button").Should().OnlyContain(b => !string.IsNullOrEmpty(b.GetAttribute("title")));
    }

    // ---------- what the third review found ----------

    // Only the first markup has it: a later one names no element any more.
    private static string IdOf(IRenderedComponent<InstallationsPage> cut, string selector)
    {
        var id = cut.Find(selector).GetAttribute("blazor:elementReference");
        id.Should().NotBeNullOrEmpty();
        return id!;
    }

    private string? LastFocused() => ((ElementReference)JSInterop.Invocations["dnShell.focusIfNone"][^1].Arguments[0]!).Id;

    private async Task<string> Stopped(string name, string folder)
    {
        var id = await Sut.InstallAsync(new InstallDraft(FakeProgramCatalog.Comfy.Id, InstallationKind.ComfyUi, name, folder));
        await Wait.Until(() => Sut.Current.Rows.First(r => r.Installation.Id == id).Installing?.Step is not null, "its first step");
        await Sut.StopAsync(id);
        return id;
    }

    // They may be the user's own pictures.
    [Fact]
    public async Task Sfw_mode_names_none_of_the_users_files()
    {
        await Stopped("New one", Target);
        Mode.Mode = DiffusionNexus.Studio.Core.Content.ContentMode.Sfw;
        Installing.Newer = [@"output\naughty nurse.png"];
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-remove");
        foreach (var ask in new[] { "Remove what is there…", "Try again" })
        {
            await Click(cut, ask);
            cut.Find(".dlg-body").TextContent.Should().NotContain("naughty").And.Contain("1 thing in it may be yours. Switch to NSFW mode to read which.");
            await Click(cut, "Cancel");
        }
    }

    // Another card lies under the dialog.
    [Fact]
    public async Task The_second_click_on_an_answer_does_nothing_to_the_card_under_it()
    {
        await Stopped("Other", Path.Combine(Root, "other"));
        await Stopped("New one", Target);
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-remove");
        await Click(cut, "Remove what is there…", ".in-card[aria-label='New one']");
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Installing.RemoveUntil = until.Task;
        var click = Click(cut, "Delete");
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("is being deleted"));

        var second = cut.InvokeAsync(() => cut.Find(".in-card[aria-label='Other'] .in-main").ClickAsync(new()));
        until.SetResult();
        await click;
        await second;
        Installing.Runs.Should().HaveCount(2);
        Sut.Current.Rows.Should().ContainSingle().Which.State.Should().Be(ProgramState.NotInstalled);
    }

    // The tile of one that was removed went, and "Stop" of the next one is where that of the one before was.
    [Fact]
    public async Task A_tile_that_goes_puts_no_other_Stop_under_the_mouse()
    {
        var c = await AddComfy("C");
        await Sut.StartAsync(c);
        var a = await Stopped("New one", Target);
        var cut = Render<DiffusionNexus.Studio.Electron.Components.Console.ProgramTiles>(p => p.Add(x => x.Rows, Sut.Current.Rows));
        Clock.Advance(TimeSpan.FromSeconds(5));
        await Sut.RemoveLeftoverAsync(a, await Sut.LookAtLeftoverAsync(a));
        cut.Render(p => p.Add(x => x.Rows, Sut.Current.Rows));
        cut.FindAll(".con-tile").Should().HaveCount(2, "Studio's own is one too");

        await cut.InvokeAsync(() => cut.Find("[aria-label='Stop C']").ClickAsync(new()));
        Sut.Current.Rows.Single(r => r.Installation.Id == c).State.Should().NotBe(ProgramState.Off);
        Clock.Advance(TimeSpan.FromMilliseconds(500));
        await cut.InvokeAsync(() => cut.Find("[aria-label='Stop C']").ClickAsync(new()));
        await Wait.Until(() => Sut.Current.Rows.Single(r => r.Installation.Id == c).State == ProgramState.Off, "its end");
    }

    // And so it is with a card.
    [Fact]
    public async Task A_card_that_goes_puts_no_other_one_under_the_mouse()
    {
        var a = await Stopped("First", Target);
        await Stopped("Second", Target + "2");
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-remove");
        var left = await Sut.LookAtLeftoverAsync(a);
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Installing.RemoveUntil = until.Task;
        var removal = Sut.RemoveLeftoverAsync(a, left);
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("is being deleted"));
        Clock.Advance(TimeSpan.FromSeconds(5));
        until.SetResult();
        await removal;
        cut.WaitForAssertion(() => cut.FindAll(".in-card").Should().ContainSingle());
        await cut.InvokeAsync(() => cut.Find(".in-main").ClickAsync(new()));
        Installing.Runs.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_program_of_somebody_else_that_ends_is_not_started_by_a_click_on_its_page()
    {
        await AddToolkit();
        Pages.Answering.Add(ToolkitPage);
        await Sut.LookAsync();
        var cut = Render<InstallationsPage>();
        cut.WaitForAssertion(() => cut.Find(".in-main").TextContent.Should().Be("Open Web UI"));
        Clock.Advance(TimeSpan.FromSeconds(5));
        Pages.Answering.Clear();
        await Sut.LookAsync();
        cut.WaitForAssertion(() => cut.Find(".in-main").TextContent.Should().Be("Launch"));
        await cut.InvokeAsync(() => cut.Find(".in-main").ClickAsync(new()));
        Programs.Starts.Should().BeEmpty();
    }

    // The question comes up anew by itself, when the look before the deletion has ended.
    [Fact]
    public async Task A_question_that_is_asked_again_takes_no_click_at_once()
    {
        await Stopped("New one", Target);
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-remove");
        await Click(cut, "Remove what is there…");
        Installing.Newer = ["mine.txt"];
        await Click(cut, "Delete");
        cut.Find(".dlg-body").TextContent.Should().Contain("mine.txt");
        await cut.InvokeAsync(() => Button(cut, "Delete").ClickAsync(new()));
        Installing.Tries.Should().Be(0);
    }

    // Deleting gigabytes takes minutes, and the button that was clicked is gone.
    [Fact]
    public async Task While_it_is_deleted_the_keyboard_focus_is_on_its_card()
    {
        await Stopped("New one", Target);
        var cut = Render<InstallationsPage>();
        cut.WaitForElement(".in-remove");
        var main = IdOf(cut, ".in-main");
        await Click(cut, "Remove what is there…");
        var until = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Installing.RemoveUntil = until.Task;
        var click = Click(cut, "Delete");
        cut.WaitForAssertion(() => JSInterop.Invocations["dnShell.focusIfNone"].Should().NotBeEmpty());
        LastFocused().Should().Be(main);
        until.SetResult();
        await click;
    }
}
