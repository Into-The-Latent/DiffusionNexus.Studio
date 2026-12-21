using Bunit;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Components.Pages.BrowseCivitai;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.BrowseCivitai;

/// <summary>
/// Browse Civitai's "Downloads go to" (#63): the folder and the two subfolder ticks, picked on the page. It edits the very
/// settings the Settings page shows, and shows no example path.
/// </summary>
public sealed class BrowseTargetTests : BunitContext
{
    private const string A = @"X:\Loras\A";
    private const string B = @"X:\Loras\B";
    private const string C = @"Y:\Loras\C";
    private const string M1 = @"X:\Models\One";
    private const string M2 = @"Y:\Models\Two";
    private const string M3 = @"Z:\Models\Off";

    private readonly FakeStudioSettingsStore _settings = new();
    private readonly LoraFolderChanges _loraChanges = new();
    private readonly ModelFolderChanges _modelChanges = new();
    private int _modelRaised;

    public BrowseTargetTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _modelChanges.Changed += () => Interlocked.Increment(ref _modelRaised);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton(_loraChanges);
        Services.AddSingleton(_modelChanges);
        Services.AddScoped<WindowFocus>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private void Loras(string? chosen, params FolderSetting[] folders) =>
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, LoraDownloadFolder: chosen)
        {
            Imported = ImportedSettings.None with { LoraFolders = folders },
        };

    private void ModelFolders(params BaseModelFolderSetting[] folders) =>
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { BaseModelFolders = folders } };

    private IRenderedComponent<BrowseTarget> RenderRow(bool models = false)
    {
        var cut = Render<BrowseTarget>(p => p.Add(t => t.Models, models));
        cut.WaitForAssertion(() => cut.FindAll(".bc-target").Should().NotBeEmpty());
        return cut;
    }

    private static AngleSharp.Dom.IElement Select(IRenderedComponent<BrowseTarget> cut) => cut.Find(".bc-target select");

    private static IReadOnlyList<(string Value, string Text)> Options(IRenderedComponent<BrowseTarget> cut) =>
        [.. cut.FindAll(".bc-target option").Select(o => (o.GetAttribute("value")!, o.TextContent))];

    private static void Do(IRenderedComponent<BrowseTarget> cut, Action act) => cut.InvokeAsync(act).GetAwaiter().GetResult();

    // ---------- the LoRA side ----------

    [Fact]
    public void TheOptions_AreTheEnabledFoldersWithAPath_InOrder_ByTheirPlace()
    {
        Loras(C, new(A, true), new(B, false), new("", true), new(C, true));

        var cut = RenderRow();

        cut.Find(".bc-target-label").TextContent.Should().Be("Downloads go to");
        Select(cut).GetAttribute("aria-label").Should().Be("Downloads go to");
        Options(cut).Should().Equal(("0", A), ("3", C));
        Select(cut).GetAttribute("value").Should().Be("3");
    }

    [Fact]
    public void AChosenFolderThatIsOff_FallsToTheFirstEnabled_AsDownloadFoldersDecides()
    {
        Loras(B, new(A, false), new(B, false), new(C, true));

        var cut = RenderRow();

        Select(cut).GetAttribute("value").Should().Be("2");
        _settings.Settings.LoraDownloadFolder.Should().Be(B, "a choice that no longer fits is never repaired in the file");
    }

    [Fact]
    public void OneFolder_StillShowsTheSelect()
    {
        Loras(null, new FolderSetting(A, true));

        var cut = RenderRow();

        Options(cut).Should().Equal(("0", A));
        Select(cut).GetAttribute("value").Should().Be("0");
    }

    [Fact]
    public void AChange_SavesThatFolder()
    {
        Loras(null, new(A, true), new(C, true));
        var cut = RenderRow();

        Do(cut, () => Select(cut).Change("1"));

        cut.WaitForAssertion(() => _settings.Settings.LoraDownloadFolder.Should().Be(C));
        _settings.SavedKeys.Should().Equal("loraDownloadFolder");
        cut.WaitForAssertion(() => Select(cut).GetAttribute("value").Should().Be("1"));
        DownloadFolders.ForLoras(_settings.Settings).Should().Be(C);
        cut.Instance.Redraws.Should().Be(0, "a saved change is what the browser shows");
    }

    [Fact]
    public void TheTicks_ShowTheSettings_AndEachSavesItsOwnFlag()
    {
        Loras(null, new FolderSetting(A, true));
        var cut = RenderRow();

        cut.Find(".bc-by-base").HasAttribute("checked").Should().BeTrue("on by default");
        cut.Find(".bc-by-category").HasAttribute("checked").Should().BeTrue("on by default");
        cut.Find(".bc-by-base").ParentElement!.TextContent.Trim().Should().Be("Base model folder");
        cut.Find(".bc-by-category").ParentElement!.TextContent.Trim().Should().Be("Category folder");
        cut.Find(".bc-by-base").ParentElement!.GetAttribute("title").Should().Be("A subfolder named after the LoRA's base model");
        cut.Find(".bc-by-category").ParentElement!.GetAttribute("title").Should().Be("A subfolder named after the LoRA's category");

        Do(cut, () => cut.Find(".bc-by-base").Change(false));
        cut.WaitForAssertion(() => (_settings.Settings.LoraSortByBaseModel, _settings.Settings.LoraSortByCategory).Should().Be((false, true)));

        Do(cut, () => cut.Find(".bc-by-category").Change(false));
        cut.WaitForAssertion(() => (_settings.Settings.LoraSortByBaseModel, _settings.Settings.LoraSortByCategory).Should().Be((false, false)));

        Do(cut, () => cut.Find(".bc-by-base").Change(true));
        cut.WaitForAssertion(() => (_settings.Settings.LoraSortByBaseModel, _settings.Settings.LoraSortByCategory).Should().Be((true, false)));
        _settings.SavedKeys.Should().Equal("loraSort", "loraSort", "loraSort");
    }

    [Fact]
    public void TwoQuickTicks_AreBothSaved()
    {
        Loras(null, new FolderSetting(A, true));
        var cut = RenderRow();
        _settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The second tick comes while the first is still being written: it keeps what the first left.
        Do(cut, () => cut.Find(".bc-by-base").Change(false));
        Do(cut, () => cut.Find(".bc-by-category").Change(false));
        _settings.SaveGate.SetResult();

        cut.WaitForAssertion(() => (_settings.Settings.LoraSortByBaseModel, _settings.Settings.LoraSortByCategory).Should().Be((false, false)));
    }

    [Fact]
    public void AFailedFolderSave_SaysWhy_AndTheSelectGoesBack()
    {
        Loras(null, new(A, true), new(C, true));
        var cut = RenderRow();
        _settings.SaveError = new InvalidDataException("the file is broken");

        Do(cut, () => Select(cut).Change("1"));

        cut.WaitForAssertion(() => cut.Find(".bc-target-error").TextContent.Should().Be("The settings could not be saved: the file is broken"));
        Select(cut).GetAttribute("value").Should().Be("0");
        cut.Instance.Redraws.Should().Be(1, "the select is drawn anew, or the browser keeps the folder that was not saved");
        _settings.Settings.LoraDownloadFolder.Should().BeNull();
    }

    [Fact]
    public void AFailedTickSave_SaysWhy_AndTheTickGoesBack()
    {
        Loras(null, new FolderSetting(A, true));
        var cut = RenderRow();
        _settings.SaveError = new IOException("the disk is away");

        Do(cut, () => cut.Find(".bc-by-category").Change(false));

        cut.WaitForAssertion(() => cut.Find(".bc-target-error").TextContent.Should().Be("The settings could not be saved: the disk is away"));
        cut.Find(".bc-by-category").HasAttribute("checked").Should().BeTrue();
        cut.Instance.Redraws.Should().Be(1, "the tick is drawn anew, or the browser keeps the tick that was not saved");
        _settings.Settings.LoraSortByCategory.Should().BeTrue();

        // The next change that works clears the sentence.
        _settings.SaveError = null;
        Do(cut, () => cut.Find(".bc-by-category").Change(false));
        cut.WaitForAssertion(() => cut.FindAll(".bc-target-error").Should().BeEmpty());
        _settings.Settings.LoraSortByCategory.Should().BeFalse();
    }

    [Fact]
    public void NoLoraFolder_SaysSo_OffersSettings_AndKeepsTheTicks()
    {
        Loras(null, new FolderSetting(A, false));
        var cut = RenderRow();

        cut.FindAll(".bc-target select").Should().BeEmpty();
        cut.Find(".bc-target-none").TextContent.Should().Be("No LoRA folder is set.");
        cut.FindAll(".bc-by-base").Should().ContainSingle();
        cut.FindAll(".bc-by-category").Should().ContainSingle();

        cut.FindAll(".bc-target .text-button").Single(b => b.TextContent == "Open Settings").Click();
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/settings");
    }

    [Fact]
    public void NoExamplePath_IsShown()
    {
        Loras(null, new FolderSetting(A, true));

        var cut = RenderRow();

        // The owner's order (#63): no preview of where a file lands, only the folder and the ticks.
        cut.Markup.Should().NotContainAny("xample", ".safetensors", "Krea 2", A + @"\");
        cut.FindAll(".lf-example").Should().BeEmpty();
    }

    [Fact]
    public void NothingIsRead_InTheStaticPrerender()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        Loras(null, new FolderSetting(A, true));

        var cut = Render<BrowseTarget>();

        _settings.LoadCalls.Should().Be(0);
        cut.FindAll(".bc-target select").Should().BeEmpty();
    }

    [Fact]
    public void TheWindowReturning_ReadsTheSettingsAgain()
    {
        Loras(null, new(A, true), new(C, true));
        var cut = RenderRow();

        // Changed in the Settings page of another window.
        Loras(C, new(A, true), new(C, true));
        cut.InvokeAsync(() => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Select(cut).GetAttribute("value").Should().Be("1"));
    }

    [Fact]
    public void AChangeOfTheLoraFolders_ReadsTheSettingsAgain()
    {
        Loras(null, new FolderSetting(A, true));
        var cut = RenderRow();

        Loras(null, new(A, true), new(C, true));
        _loraChanges.Raise();

        cut.WaitForAssertion(() => Options(cut).Should().Equal(("0", A), ("1", C)));
    }

    // ---------- the Models side ----------

    [Fact]
    public void TheModelsSide_ListsTheModelFolders_AndHasNoTicks()
    {
        Loras(null, new FolderSetting(A, true));
        ModelFolders(new(M1, true, false), new(M3, false, true), new(M2, true, false));

        var cut = RenderRow(models: true);

        Options(cut).Should().Equal(("0", M1), ("2", M2));
        Select(cut).GetAttribute("value").Should().Be("0", "the mark is on a folder that is off: the first enabled takes it");
        cut.FindAll(".bc-by-base").Should().BeEmpty();
        cut.FindAll(".bc-by-category").Should().BeEmpty();
    }

    [Fact]
    public void AChangeOnTheModelsSide_MarksThatFolderDefault_AndClearsTheOthers()
    {
        ModelFolders(new(M1, true, true), new(M3, false, false), new(M2, true, false));
        var cut = RenderRow(models: true);
        var loads = _settings.LoadCalls;

        Do(cut, () => Select(cut).Change("2"));

        cut.WaitForAssertion(() => _settings.Settings.Imported.BaseModelFolders.Should().Equal(
            new BaseModelFolderSetting(M1, true, false), new BaseModelFolderSetting(M3, false, false), new BaseModelFolderSetting(M2, true, true)));
        _settings.SavedKeys.Should().Equal("baseModelFolders");
        cut.WaitForAssertion(() => Select(cut).GetAttribute("value").Should().Be("2"));
        Volatile.Read(ref _modelRaised).Should().Be(1, "whoever changes the model folder list raises ModelFolderChanges");
        _settings.LoadCalls.Should().Be(loads, "its own raise is not read again");
    }

    [Fact]
    public void OneModelFolderListedTwice_OnlyTheChosenPlaceIsMarked()
    {
        ModelFolders(new(M1, true, true), new(M1, true, false));
        var cut = RenderRow(models: true);

        Do(cut, () => Select(cut).Change("1"));

        cut.WaitForAssertion(() => _settings.Settings.Imported.BaseModelFolders.Should().Equal(
            new BaseModelFolderSetting(M1, true, false), new BaseModelFolderSetting(M1, true, true)));
    }

    [Fact]
    public void AModelListThatChangedSinceTheRead_IsLeftAlone_AndTheSelectShowsTheFile()
    {
        ModelFolders(new(M1, true, true), new(M2, true, false));
        var cut = RenderRow(models: true);

        // An import (or another window) changed the list after the row read it: place 1 holds another folder now.
        ModelFolders(new(M1, true, true), new(M3, true, false), new(M2, true, false));
        Do(cut, () => Select(cut).Change("1"));

        cut.WaitForAssertion(() => Options(cut).Should().Equal(("0", M1), ("1", M3), ("2", M2)));
        _settings.Settings.Imported.BaseModelFolders.Should().Equal(
            new BaseModelFolderSetting(M1, true, true), new BaseModelFolderSetting(M3, true, false), new BaseModelFolderSetting(M2, true, false));
        Select(cut).GetAttribute("value").Should().Be("0");
        cut.Instance.Redraws.Should().Be(1, "the browser shows the place that was clicked, not the file's mark");
        Volatile.Read(ref _modelRaised).Should().Be(0);
    }

    [Fact]
    public void AFailedModelSave_SaysWhy_AndTheSelectGoesBack()
    {
        ModelFolders(new(M1, true, true), new(M2, true, false));
        var cut = RenderRow(models: true);
        _settings.SaveError = new UnauthorizedAccessException("no rights");

        Do(cut, () => Select(cut).Change("1"));

        cut.WaitForAssertion(() => cut.Find(".bc-target-error").TextContent.Should().Be("The settings could not be saved: no rights"));
        Select(cut).GetAttribute("value").Should().Be("0");
        cut.Instance.Redraws.Should().Be(1);
        _settings.Settings.Imported.BaseModelFolders![0].IsDefault.Should().BeTrue();
    }

    [Fact]
    public void NoModelFolder_SaysSo_AndOffersSettings()
    {
        Loras(null, new FolderSetting(A, true));
        ModelFolders(new BaseModelFolderSetting("  ", true, true));

        var cut = RenderRow(models: true);

        cut.FindAll(".bc-target select").Should().BeEmpty();
        cut.Find(".bc-target-none").TextContent.Should().Be("No model folder is set.");
        cut.FindAll(".bc-target .text-button").Select(b => b.TextContent).Should().Equal("Open Settings");
        cut.FindAll(".bc-by-base").Should().BeEmpty();
    }

    [Fact]
    public void AChangeOfTheModelFoldersElsewhere_ReadsTheSettingsAgain()
    {
        ModelFolders(new BaseModelFolderSetting(M1, true, true));
        var cut = RenderRow(models: true);

        ModelFolders(new(M1, true, false), new(M2, true, true));
        _modelChanges.Raise();

        cut.WaitForAssertion(() => Select(cut).GetAttribute("value").Should().Be("1"));
    }
}
