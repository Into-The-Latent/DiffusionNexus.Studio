using Bunit;
using DiffusionNexus.Studio.Electron.Components.Engine;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Engine;

/// <summary>"Set up the engine" (#117): whether it will work, what it means for this PC, and where it goes.</summary>
public class SetUpEngineDialogTests : EngineContext
{
    private const long GB = EngineStates.GB;
    private int _closed;

    private static EngineOffer Offer(string folder = EngineStates.Folder) =>
        new(EngineStates.Card(), folder, 105 * GB, 5 * GB, "Qwen3-VL-8B-Caption.Q6_K", 7 * GB, null, NeedsGit: false, NeedsVcRuntime: false, null);

    private IRenderedComponent<SetUpEngineDialog> Open(EngineOffer offer)
    {
        TheEngine.Offer = _ => Task.FromResult(offer);
        return Answered(Render<SetUpEngineDialog>(p => p.Add(d => d.OnClose, () => _closed++)));
    }

    // The PC is checked away from the window's thread.
    private static IRenderedComponent<SetUpEngineDialog> Answered(IRenderedComponent<SetUpEngineDialog> cut)
    {
        cut.WaitForAssertion(() => cut.FindAll(".eng-asking").Should().BeEmpty());
        return cut;
    }

    private static bool IsInstallOff(IRenderedComponent<SetUpEngineDialog> cut) => cut.Find(".dlg-go").HasAttribute("disabled");

    [Fact]
    public void APcThatCanDoIt_SeesTheCard_TheSizesAndTheFolder()
    {
        var cut = Open(Offer());

        cut.Find(".eng-ok").TextContent.Should().Contain("This will work on your PC").And.Contain("NVIDIA GeForce RTX 4080 with 16 GB");
        cut.FindAll(".eng-list tr").Select(r => r.LastElementChild!.TextContent.Trim()).Should().Equal("5.0 GB", "7.0 GB");
        cut.Find(".eng-path input").GetAttribute("value").Should().Be(EngineStates.Folder);
        cut.Find(".eng-free").TextContent.Should().Be("105.0 GB free on X:");
        cut.Find(".dlg-sum").TextContent.Should().Be("12.0 GB");
        cut.Markup.Should().NotContain("Git").And.NotContain("Visual C++");
    }

    [Fact]
    public void Install_BeginsWithTheOfferThatIsShown_AndCloses()
    {
        var offer = Offer();
        var cut = Open(offer);

        Click(cut, "Install");

        TheEngine.Installed.Should().BeSameAs(offer);
        _closed.Should().Be(1);
    }

    [Fact]
    public void Cancel_InstallsNothing()
    {
        var cut = Open(Offer());

        Click(cut, "Cancel");

        TheEngine.Installed.Should().BeNull();
        _closed.Should().Be(1);
    }

    [Fact]
    public void ACardThatCannotDoIt_IsNamed_AndThereIsNothingToInstall()
    {
        var card = EngineStates.Card(gigabytes: 6);
        var cut = Open(Offer() with { Card = card, Problem = card.Problem });

        cut.Find(".eng-no").TextContent.Should().Contain("Not possible on this PC").And.Contain("has 6 GB of memory");
        Buttons(cut).Should().Equal("Close");
        cut.FindAll(".eng-list, .eng-path").Should().BeEmpty();
        cut.Find(".dlg-sum").TextContent.Should().BeEmpty("nothing will be installed");
    }

    [Fact]
    public void TooLittleSpace_IsSaid_AndAnotherFolderCanBeChosen()
    {
        var cut = Open(Offer() with { FreeBytes = 3 * GB, Problem = "There is not enough space on X:. 12.0 GB are needed, 3.0 GB are free." });

        cut.Find("[role=alert]").TextContent.Should().Contain("There is not enough space on X:.");
        IsInstallOff(cut).Should().BeTrue();
        cut.FindAll(".eng-path button").Single().HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void AModelThatIsThere_IsNotDownloaded_AndTheDialogSaysWhereItIs()
    {
        var cut = Open(Offer() with { ModelBytes = 0, ModelIsAt = @"X:\Fixture\Models" });

        var row = cut.FindAll(".eng-list tr")[1].TextContent;
        row.Should().Contain("nothing to download").And.Contain(@"X:\Fixture\Models");
        cut.Find(".dlg-sum").TextContent.Should().Be("5.0 GB");
    }

    [Theory]
    [InlineData(true, false, "Git is missing on this PC", "Windows may ask for your permission.")]
    [InlineData(false, true, "Microsoft's Visual C++ runtime is missing on this PC", "Windows may ask for your permission.")]
    [InlineData(true, true, "Git and Microsoft's Visual C++ runtime are missing on this PC", "Windows may ask for your permission for each of the two.")]
    public void WhatElseGetsInstalled_IsSaidBefore(bool git, bool runtime, string missing, string permission)
    {
        var cut = Open(Offer() with { NeedsGit = git, NeedsVcRuntime = runtime });

        cut.Find(".eng-also").TextContent.Should().Contain(missing).And.Contain(permission);
    }

    [Fact]
    public void WhenWindowsDoesNotNameTheFreeSpace_NoneIsShown()
    {
        var cut = Open(Offer() with { FreeBytes = null });

        cut.FindAll(".eng-free").Should().BeEmpty();
        IsInstallOff(cut).Should().BeFalse();
    }

    [Fact]
    public void AnotherFolder_IsCheckedAnew()
    {
        var cut = Open(Offer());
        TheEngine.Offer = folder => Task.FromResult(Offer(@"Y:\Games\DiffusionNexusEngine") with { FreeBytes = 20 * GB });
        Shell.PickedFolder = @"Y:\Games";

        Click(cut, "Change…");

        cut.WaitForAssertion(() => cut.Find(".eng-path input").GetAttribute("value").Should().Be(@"Y:\Games\DiffusionNexusEngine"));
        TheEngine.Calls.Should().Equal("offer", @"offer Y:\Games");
        cut.Find(".eng-inside").TextContent.Should().Be("The engine gets a folder of its own in the one you chose.", "that one may be empty: ComfyUI, or a drive");
        cut.Find(".eng-free").TextContent.Should().Be("20.0 GB free on Y:");
    }

    [Fact]
    public void AFolderDialogThatWasCancelled_ChangesNothing()
    {
        var cut = Open(Offer());
        Shell.PickedFolder = null;

        Click(cut, "Change…");

        TheEngine.Calls.Should().Equal("offer");
        IsInstallOff(cut).Should().BeFalse();
    }

    [Fact]
    public async Task WhileAFolderIsChecked_NothingCanBeInstalled_AndAnOldAnswerIsDropped()
    {
        var cut = Open(Offer());
        var (slow, quick) = (new TaskCompletionSource<EngineOffer>(), new TaskCompletionSource<EngineOffer>());
        TheEngine.Offer = folder => folder == @"Y:\Slow" ? slow.Task : quick.Task;
        Shell.PickedFolder = @"Y:\Slow";
        Click(cut, "Change…");
        IsInstallOff(cut).Should().BeTrue();
        Shell.PickedFolder = @"Z:\Quick";
        Click(cut, "Change…");

        // Asked away from the window's thread, and nothing is drawn when that has happened.
        await Wait.Until(() => TheEngine.Calls.Count == 3, "both questions");
        TheEngine.Calls.Should().BeEquivalentTo("offer", @"offer Y:\Slow", @"offer Z:\Quick");
        await cut.InvokeAsync(() => quick.SetResult(Offer(@"Z:\Quick")));
        cut.WaitForAssertion(() => IsInstallOff(cut).Should().BeFalse());
        var before = cut.RenderCount;
        slow.SetResult(Offer(@"Y:\Slow"));
        cut.WaitForState(() => cut.RenderCount > before);

        cut.Find(".eng-path input").GetAttribute("value").Should().Be(@"Z:\Quick");
        Click(cut, "Install");
        TheEngine.Installed!.Folder.Should().Be(@"Z:\Quick");
    }

    [Fact]
    public void WhileThePcIsChecked_TheDialogSaysSo()
    {
        TheEngine.Offer = _ => new TaskCompletionSource<EngineOffer>().Task;
        var cut = Render<SetUpEngineDialog>(p => p.Add(d => d.OnClose, () => _closed++));

        cut.Find("[role=status]").TextContent.Should().Contain("Studio looks at this PC");
        IsInstallOff(cut).Should().BeTrue();
    }

    [Fact]
    public void ACheckThatFails_LeavesASentence_AndNoInstall()
    {
        TheEngine.Offer = _ => throw new IOException(@"X:\Fixture is broken");
        var cut = Answered(Render<SetUpEngineDialog>(p => p.Add(d => d.OnClose, () => _closed++)));

        cut.Find("[role=alert]").TextContent.Should().Contain("could not be checked").And.NotContain("Fixture");
        Buttons(cut).Should().Equal("Close");
    }
}
