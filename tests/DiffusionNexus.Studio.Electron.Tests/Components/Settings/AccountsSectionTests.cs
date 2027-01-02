using Bunit;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using DiffusionNexus.Studio.Electron.Services.Accounts;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>Settings, "Accounts" (#42): the Civitai and Hugging Face keys. The page never shows a key, not even the typed one.</summary>
public class AccountsSectionTests : SettingsSectionContext
{
    private static readonly TimeSpan Patience = PatientWaits.Guard;

    private const string Key = "fixture-secret-key-1234";

    private IRenderedComponent<AccountsSection> RenderSection()
    {
        var cut = Render<AccountsSection>();
        cut.WaitForAssertion(() => cut.FindAll(".li-loading").Should().BeEmpty(), Patience);
        return cut;
    }

    private static AngleSharp.Dom.IElement Block(IRenderedComponent<AccountsSection> cut, ApiKeyKind kind) =>
        cut.Find(kind == ApiKeyKind.Civitai ? ".ak-civitai" : ".ak-huggingface");

    private static string State(IRenderedComponent<AccountsSection> cut, ApiKeyKind kind) =>
        Block(cut, kind).QuerySelector(".ak-state")!.TextContent.Trim();

    private static void Type(IRenderedComponent<AccountsSection> cut, ApiKeyKind kind, string text) =>
        Do(cut, () => Block(cut, kind).QuerySelector(".ak-box")!.Input(text));

    private static void Press(IRenderedComponent<AccountsSection> cut, ApiKeyKind kind, string button) =>
        Do(cut, () => Block(cut, kind).QuerySelector(button)!.Click());

    private static void NoKeyIn(IRenderedComponent<AccountsSection> cut) =>
        cut.Markup.Should().NotContain(Key).And.NotContain(new string([.. Key.Reverse()]));

    [Fact]
    public void NoKey_SaysNoKey()
    {
        var cut = RenderSection();

        cut.Find(".li-heading").TextContent.Should().Be("Accounts");
        cut.Markup.Should().Contain("Kept encrypted on this PC. Civitai needs a key for many downloads, Hugging Face only for some models.");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-what")!.TextContent.Should().Be(
            "The key is free. Studio needs it for many downloads, and to ask what a training at Civitai costs. Studio pays nothing with it until you have seen the price and clicked on it.");
        Block(cut, ApiKeyKind.HuggingFace).QuerySelector(".ak-what").Should().BeNull();
        State(cut, ApiKeyKind.Civitai).Should().Be("No key");
        State(cut, ApiKeyKind.HuggingFace).Should().Be("No key");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-remove").Should().BeNull();
    }

    [Fact]
    public void SettingsThatCannotBeRead_AreNotNoKey()
    {
        Settings.IsUnread = true;

        State(RenderSection(), ApiKeyKind.Civitai).Should().Be("The settings cannot be read right now.");
    }

    [Fact]
    public async Task SavedKey_SaysSaved_AndTheBoxIsEmpty()
    {
        await Keys.SaveAsync(ApiKeyKind.Civitai, Key);

        var cut = RenderSection();

        State(cut, ApiKeyKind.Civitai).Should().Be("A key is saved");
        State(cut, ApiKeyKind.HuggingFace).Should().Be("No key");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-box")!.HasAttribute("value").Should().BeFalse();
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-remove").Should().NotBeNull();
        NoKeyIn(cut);
    }

    [Fact]
    public void Unreadable_SaysEnterAgain()
    {
        Settings.Settings = new StudioSettings(UpdateChannel.Stable)
        {
            Imported = ImportedSettings.None with { HuggingfaceApiKeyProtected = "from another PC" },
        };
        Protector.Unreadable = true;

        var cut = RenderSection();

        State(cut, ApiKeyKind.HuggingFace).Should().Be("The saved key cannot be read on this PC. Enter it again.");
    }

    [Fact]
    public async Task Save_Works_StoresTheKey()
    {
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai).Should().Be("A key is saved · Works"), Patience);
        (await Keys.GetAsync(ApiKeyKind.Civitai)).Should().Be(Key);
        Check.Checked.Should().Equal((ApiKeyKind.Civitai, Key));
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-save")!.HasAttribute("disabled").Should().BeTrue("the box is empty again");
        (await Keys.GetStateAsync(ApiKeyKind.HuggingFace)).Should().Be(ApiKeyState.None);
    }

    [Fact]
    public async Task Save_Rejected_StoresNothing_AndKeepsTheText()
    {
        Check.Answer = new KeyCheck(KeyVerdict.Rejected, "Civitai did not accept this key.");
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".li-error")!.TextContent
            .Should().Be("Civitai did not accept this key."), Patience);
        State(cut, ApiKeyKind.Civitai).Should().Be("No key");
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-save")!.HasAttribute("disabled").Should().BeFalse("the text is still in the box");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-anyway")!.TextContent.Should().Be("Save it anyway");
    }

    [Fact]
    public async Task Rejected_SaveItAnyway_StoresTheKey_AndSaysItWasNotAccepted()
    {
        Check.Answer = new KeyCheck(KeyVerdict.Rejected, "Civitai did not accept this key.");
        var cut = RenderSection();
        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");
        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-anyway").Should().NotBeNull(), Patience);

        Press(cut, ApiKeyKind.Civitai, ".ak-anyway");

        cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai)
            .Should().Be("A key is saved · It was not accepted when it was tried"), Patience);
        (await Keys.GetAsync(ApiKeyKind.Civitai)).Should().Be(Key);
        Check.Checked.Should().ContainSingle("it is saved without another check");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".li-error").Should().BeNull();
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-anyway").Should().BeNull();
        NoKeyIn(cut);
    }

    [Fact]
    public void Rejected_ThenTypingAgain_TakesSaveItAnywayAway()
    {
        Check.Answer = new KeyCheck(KeyVerdict.Rejected, "Civitai did not accept this key.");
        var cut = RenderSection();
        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");
        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-anyway").Should().NotBeNull(), Patience);

        Type(cut, ApiKeyKind.Civitai, Key + "5");

        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-anyway").Should().BeNull("another text was never tried");
    }

    [Fact]
    public async Task Save_NotChecked_StoresTheKey_AndSaysWhy()
    {
        Check.Answer = new KeyCheck(KeyVerdict.NotChecked, "It could not be tried: no connection to Hugging Face.");
        var cut = RenderSection();

        Type(cut, ApiKeyKind.HuggingFace, Key);
        Press(cut, ApiKeyKind.HuggingFace, ".ak-save");

        cut.WaitForAssertion(() => State(cut, ApiKeyKind.HuggingFace)
            .Should().Be("A key is saved · It could not be tried: no connection to Hugging Face."), Patience);
        (await Keys.GetAsync(ApiKeyKind.HuggingFace)).Should().Be(Key);
    }

    [Fact]
    public async Task Save_WithBlanksAround_StoresTheCleanKey()
    {
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, "  " + Key + "\r\n");
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai).Should().Be("A key is saved · Works"), Patience);
        (await Keys.GetAsync(ApiKeyKind.Civitai)).Should().Be(Key);
        Check.Checked.Should().Equal((ApiKeyKind.Civitai, Key));
    }

    [Fact]
    public void Save_EmptyBox_IsOff()
    {
        var cut = RenderSection();

        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-save")!.HasAttribute("disabled").Should().BeTrue();
        Type(cut, ApiKeyKind.Civitai, "   ");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-save")!.HasAttribute("disabled").Should().BeTrue();
        Type(cut, ApiKeyKind.Civitai, "x");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-save")!.HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task WhileTrying_TheButtonsAreOff()
    {
        await Keys.SaveAsync(ApiKeyKind.Civitai, "older");
        Check.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-state")!.TextContent.Should().Contain("Trying the key"), Patience);
        var block = Block(cut, ApiKeyKind.Civitai);
        block.QuerySelector(".ak-box")!.HasAttribute("disabled").Should().BeTrue();
        block.QuerySelector(".ak-save")!.HasAttribute("disabled").Should().BeTrue();
        block.QuerySelector(".ak-remove")!.HasAttribute("disabled").Should().BeTrue();

        Check.Gate.SetResult();

        cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai).Should().Be("A key is saved · Works"), Patience);
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-box")!.HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task Remove_Asks_ThenRemoves()
    {
        await Keys.SaveAsync(ApiKeyKind.Civitai, Key);
        var cut = RenderSection();

        Press(cut, ApiKeyKind.Civitai, ".ak-remove");

        cut.Find(".dlg h3").TextContent.Should().Be("Remove the Civitai key?");
        cut.Find(".dlg-body").TextContent.Trim().Should().Be("Downloads that need it will fail until you enter one again.");
        cut.Find(".dlg-go").TextContent.Should().Be("Remove");
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.Saved);

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai).Should().Be("No key"), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
    }

    [Fact]
    public async Task Remove_Cancelled_KeepsTheKey()
    {
        await Keys.SaveAsync(ApiKeyKind.HuggingFace, Key);
        var cut = RenderSection();

        Press(cut, ApiKeyKind.HuggingFace, ".ak-remove");
        cut.Find(".dlg h3").TextContent.Should().Be("Remove the Hugging Face key?");
        Do(cut, () => cut.Find(".dlg-cancel").Click());

        cut.FindAll(".dlg").Should().BeEmpty();
        (await Keys.GetAsync(ApiKeyKind.HuggingFace)).Should().Be(Key);
    }

    [Fact]
    public async Task ASaveThatFails_SaysWhy_AndChangesNothing()
    {
        var cut = RenderSection();
        Settings.SaveError = new InvalidDataException("the file is broken");

        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".li-error")!.TextContent
            .Should().Be("The settings could not be saved: the file is broken"), Patience);
        State(cut, ApiKeyKind.Civitai).Should().Be("No key");
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-save")!.HasAttribute("disabled").Should().BeFalse("the text is still in the box");
        Settings.SaveError = null;
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
        NoKeyIn(cut);
    }

    [Theory]
    [InlineData(KeyVerdict.Works)]
    [InlineData(KeyVerdict.Rejected)]
    [InlineData(KeyVerdict.NotChecked)]
    public void TheKey_IsNeverInTheMarkup(KeyVerdict verdict)
    {
        Check.Answer = new KeyCheck(verdict, verdict == KeyVerdict.Rejected ? "Civitai did not accept this key." : "It could not be tried: x.");
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, Key);
        NoKeyIn(cut);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".lv-waiting").Should().BeNull(), Patience);
        NoKeyIn(cut);

        if (verdict == KeyVerdict.Rejected)
        {
            Press(cut, ApiKeyKind.Civitai, ".ak-anyway");
            cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai).Should().StartWith("A key is saved"), Patience);
            NoKeyIn(cut);
        }
    }

    [Theory]
    [InlineData(ApiKeyKind.Civitai, "https://civitai.com/user/account", "Create a key on Civitai")]
    [InlineData(ApiKeyKind.HuggingFace, "https://huggingface.co/settings/tokens", "Create a key on Hugging Face")]
    public void GetAKey_OpensTheSite(ApiKeyKind kind, string url, string label)
    {
        var cut = RenderSection();

        Block(cut, kind).QuerySelector(".ak-get")!.TextContent.Should().Be(label);
        Press(cut, kind, ".ak-get");

        Shell.OpenedUrls.Should().Equal(url);
    }

    // ---------- review round 1 ----------

    private static void Until(Func<bool> condition) =>
        SpinWait.SpinUntil(condition, Patience).Should().BeTrue("the key must arrive in the settings");

    [Fact]
    public void AnImport_ShowsItsKeyAsSaved()
    {
        var cut = RenderSection();
        State(cut, ApiKeyKind.Civitai).Should().Be("No key");

        Settings.Settings = Settings.Settings with
        {
            Imported = Settings.Settings.Imported with { CivitaiApiKeyProtected = new string([.. Key.Reverse()]) },
        };
        Import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 0, 10, null));

        cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai).Should().Be("A key is saved"), Patience);
        NoKeyIn(cut);
    }

    [Fact]
    public async Task AQueuedKeySave_IsSaved_AlsoWhenThePageIsLeft()
    {
        var cut = RenderSection();
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");
        Type(cut, ApiKeyKind.HuggingFace, Key + "-hf");
        Press(cut, ApiKeyKind.HuggingFace, ".ak-save");
        await DisposeComponentsAsync();
        Settings.SaveGate.SetResult();

        // Review round 2: both waited for, not one and then the other read.
        Until(() => Settings.Settings.Imported is { HuggingfaceApiKeyProtected: not null, CivitaiApiKeyProtected: not null });
        (await Keys.GetAsync(ApiKeyKind.Civitai)).Should().Be(Key);
        (await Keys.GetAsync(ApiKeyKind.HuggingFace)).Should().Be(Key + "-hf");
    }

    // Pressing Save is the intent: a check that ends after the page was left still saves a key that works.
    [Fact]
    public async Task AKeyBeingTriedWhenThePageIsLeft_IsSavedWhenItWorks()
    {
        Check.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");
        await DisposeComponentsAsync();
        Check.Gate.SetResult();

        Until(() => Settings.Settings.Imported.CivitaiApiKeyProtected is not null);
        (await Keys.GetAsync(ApiKeyKind.Civitai)).Should().Be(Key);
    }

    [Fact]
    public async Task AKeyWindowsCannotProtect_SaysSo_AndKeepsThePage()
    {
        Protector.CannotProtect = true;
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, Key);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".li-error")!.TextContent
            .Should().Be("The key could not be stored: Windows could not protect it."), Patience);
        State(cut, ApiKeyKind.Civitai).Should().Be("No key");
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
        NoKeyIn(cut);

        // The circuit lives on: the page still answers.
        Protector.CannotProtect = false;
        Press(cut, ApiKeyKind.Civitai, ".ak-save");
        cut.WaitForAssertion(() => State(cut, ApiKeyKind.Civitai).Should().Be("A key is saved · Works"), Patience);
    }

    // ---------- review round 2 ----------

    // A key with a character no key has can never be sent: said so, and no "Save it anyway".
    [Theory]
    [InlineData("abcä123")]
    [InlineData("abc\u200B123")]
    [InlineData("abc 123")]
    public async Task AKeyThatCannotBeAKey_SaysSo_AndOffersNoSaveAnyway(string typed)
    {
        Check.Answer = new KeyCheck(KeyVerdict.NotAKey, ApiKeyCheck.NotAKeyText);
        var cut = RenderSection();

        Type(cut, ApiKeyKind.Civitai, typed);
        Press(cut, ApiKeyKind.Civitai, ".ak-save");

        cut.WaitForAssertion(() => Block(cut, ApiKeyKind.Civitai).QuerySelector(".li-error")!.TextContent
            .Should().Be("This does not look like a key: it holds a character a key cannot have."), Patience);
        Block(cut, ApiKeyKind.Civitai).QuerySelector(".ak-anyway").Should().BeNull();
        State(cut, ApiKeyKind.Civitai).Should().Be("No key");
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
        cut.Markup.Should().NotContain(typed);
    }
}
