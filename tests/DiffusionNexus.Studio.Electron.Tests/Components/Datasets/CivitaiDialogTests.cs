using System.Net;
using System.Text;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Civitai.Training;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Accounts;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Moq;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Train at Civitai…" (#182): the key, the prices and the Buzz, with a made-up Civitai and a made-up key. Nothing is sent, and nothing can be started.</summary>
public class CivitaiDialogTests : DatasetPagesContext
{
    private const string Address = "datasets/Robot?v=1&step=train", Key = "made-up-key-0123456789", Sentence = "A robot stands at the harbour and looks out at the sea.";

    private readonly ManualClock _clock = new(DateTimeOffset.UtcNow);

    protected override TimeProvider Clock => _clock;

    // Three pictures with sentences, and the trigger word "sks".
    public CivitaiDialogTests()
    {
        foreach (var name in new[] { "harbour", "beach", "street" })
        {
            Fixture.Picture($@"Robot\V1\{name}.png");
            Fixture.Write($@"Robot\V1\{name}.txt", Sentence);
        }

        CheckFile.Change(Folder, r => r with { Settings = r.Settings with { Trigger = "sks" } });
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    // ---------- helpers ----------

    private IRenderedComponent<IComponent> Page()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(Address);
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".train").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
    }

    /// <summary>With a key the prices, without one the page about the key.</summary>
    private async Task<IRenderedComponent<IComponent>> OpenAsync(string? key = Key)
    {
        if (key is not null) await Keys.SaveAsync(ApiKeyKind.Civitai, key);
        var cut = Page();
        Press(cut, "Train at Civitai…");
        Until(cut, () => cut.FindAll(key is null ? ".cv-key" : ".cv-cols").Should().NotBeEmpty());
        return cut;
    }

    private static void Until(IRenderedComponent<IComponent> cut, Action holds) => cut.WaitForAssertion(holds, PatientWaits.Guard);

    private static void Press(IRenderedComponent<IComponent> cut, string text) => Do(cut, () => cut.FindAll("button").Single(b => Text(b) == text).Click());

    /// <summary>Types, and waits until Studio has asked for the numbers.</summary>
    private void Type(IRenderedComponent<IComponent> cut, string css, string text)
    {
        Do(cut, () => cut.Find(css).Input(text));
        _clock.Advance(TimeSpan.FromMilliseconds(500));
    }

    private static string Text(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Value(IRenderedComponent<IComponent> cut, string css) => cut.Find(css).GetAttribute("value") ?? "";

    private static string Buzz(IRenderedComponent<IComponent> cut) => Text(cut.Find(".cv-buzz"));

    private static string Sum(IRenderedComponent<IComponent> cut) => Text(cut.Find(".dlg-sum"));

    private static string[] Prices(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".cv-base option").Select(Text)];

    private static IElement Kind(IRenderedComponent<IComponent> cut, string kind) => cut.Find($".cv-kind[data-kind={kind}]");

    private static (string Have, string Enough, string From) Said(IRenderedComponent<IComponent> cut, string kind) =>
        (Text(Kind(cut, kind).QuerySelector(".cv-have")!), Text(Kind(cut, kind).QuerySelector(".cv-enough")!), Text(Kind(cut, kind).QuerySelector(".cv-from")!));

    private static string Fact(IRenderedComponent<IComponent> cut, string name) => Text(cut.FindAll(".cv-facts dt").Single(d => Text(d) == name).NextElementSibling!);

    private static void Choose(IRenderedComponent<IComponent> cut, string id) => Do(cut, () => cut.Find(".cv-base").Change(id));

    // ---------- the Train step ----------

    [Fact]
    public void TheTrainStep_HasBothWays()
    {
        var cut = Page();

        cut.FindAll(".train button").Select(Text).Take(3).Should().Equal("Train with AI-Toolkit…", "Train at Civitai…", "Export for training…");
        cut.Find(".train .primary").GetAttribute("title").Should().Be("On this PC, with the AI-Toolkit you have.");
        cut.Find(".train .train-civitai").GetAttribute("title").Should().Be("On Civitai's computers, paid with your Buzz. You see the price before anything is sent.");
        Civitai.Asked.Should().BeEmpty("nobody asked for a price yet");
        Civitai.BalanceAsked.Should().Be(0);
    }

    [Fact]
    public void WithoutAnyFile_ThereIsNothingToTrain()
    {
        Directory.Delete(Folder, recursive: true);
        Directory.CreateDirectory(Folder);

        Page().Find(".train .train-civitai").HasAttribute("disabled").Should().BeTrue();
    }

    // ---------- the key ----------

    [Fact]
    public async Task WithoutAKey_ThePageSaysWhatItIsAndWhatItCosts()
    {
        var cut = await OpenAsync(key: null);

        cut.Find(".dlg h3").TextContent.Should().Be("Train Robot, V1 at Civitai");
        var page = Text(cut.Find(".cv-key"));
        page.Should().Contain("Connect Studio to your Civitai account")
            .And.Contain("The key is free Making one costs nothing. Having one costs nothing. Asking for a price costs nothing.")
            .And.Contain("A training started with it costs Buzz Buzz is Civitai's virtual currency, and the key lets Studio pay with yours. Studio always shows you the price first and pays nothing until you click on it.")
            .And.Contain("Keep the key to yourself: whoever has it can spend your Buzz too.")
            .And.Contain("Copy the key right away, because Civitai shows it only once. Then paste it here.")
            .And.Contain("You can remove it in Settings at any time.");
        cut.FindAll(".cv-key ol li").Should().HaveCount(3);
        Sum(cut).Should().Be("Nothing has been sent or paid.");
        cut.FindAll(".dlg-go").Should().BeEmpty();
        Civitai.Asked.Should().BeEmpty();

        Press(cut, "Create a key on Civitai");
        Shell.OpenedUrls.Should().Equal("https://civitai.com/user/account");
    }

    [Fact]
    public async Task AKeyThatWorks_LeadsToThePrices()
    {
        var cut = await OpenAsync(key: null);
        cut.Find(".cv-save").HasAttribute("disabled").Should().BeTrue();

        Do(cut, () => cut.Find(".cv-box").Input($"  {Key}\n"));
        cut.Markup.Should().NotContain(Key);
        Press(cut, "Save and go on");

        Until(cut, () => Buzz(cut).Should().Be("500 blue Buzz"));
        KeyCheck.Checked.Should().Equal((ApiKeyKind.Civitai, Key));
        (await Keys.GetAsync(ApiKeyKind.Civitai)).Should().Be(Key);
        cut.Markup.Should().NotContain(Key);
    }

    [Fact]
    public async Task ARejectedKey_CanBeSavedAllTheSame()
    {
        KeyCheck.Answer = new KeyCheck(KeyVerdict.Rejected, "Civitai did not accept this key.");
        var cut = await OpenAsync(key: null);
        Do(cut, () => cut.Find(".cv-box").Input(Key));
        Press(cut, "Save and go on");

        Until(cut, () => Text(cut.Find(".cv-key [role=alert]")).Should().Be("Civitai did not accept this key."));
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);

        // Another text was not tried yet.
        Do(cut, () => cut.Find(".cv-box").Input(Key + "x"));
        cut.FindAll(".cv-anyway").Should().BeEmpty();
        Press(cut, "Save and go on");
        Until(cut, () => Text(cut.Find(".cv-refused")).Should().Be("Civitai did not accept this key. Save it anyway"));
        Press(cut, "Save it anyway");

        Until(cut, () => cut.FindAll(".cv-cols").Should().NotBeEmpty());
        (await Keys.GetAsync(ApiKeyKind.Civitai)).Should().Be(Key + "x");
    }

    [Fact]
    public async Task ATextThatIsNoKey_IsNotSaved()
    {
        KeyCheck.Answer = new KeyCheck(KeyVerdict.NotAKey, ApiKeyCheck.NotAKeyText);
        var cut = await OpenAsync(key: null);
        Do(cut, () => cut.Find(".cv-box").Input("my key"));
        Press(cut, "Save and go on");

        Until(cut, () => Text(cut.Find(".cv-key [role=alert]")).Should().Be(ApiKeyCheck.NotAKeyText));
        cut.FindAll(".cv-anyway").Should().BeEmpty();
        (await Keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
    }

    [Fact]
    public async Task AKeyWindowsCannotProtect_IsSaid()
    {
        KeyProtector.CannotProtect = true;
        var cut = await OpenAsync(key: null);
        Do(cut, () => cut.Find(".cv-box").Input(Key));
        Press(cut, "Save and go on");

        Until(cut, () => Text(cut.Find(".cv-key [role=alert]")).Should().Be("The key could not be stored: Windows could not protect it."));
    }

    [Fact]
    public async Task AKeyFromAnotherPc_IsAskedForAgain()
    {
        await Keys.SaveAsync(ApiKeyKind.Civitai, Key);
        KeyProtector.Unreadable = true;

        var cut = await OpenAsync(key: null);

        Text(cut.Find(".cv-why")).Should().Be("The saved key cannot be read on this PC. Enter it again.");
    }

    [Fact]
    public async Task AKeyCivitaiDoesNotTakeAnyMore_IsAskedForAgain()
    {
        Civitai.Price = (_, _) => new PriceAnswer(PriceState.KeyRefused, Status: 401);
        await Keys.SaveAsync(ApiKeyKind.Civitai, Key);
        var cut = await OpenAsync(key: null);
        Text(cut.Find(".cv-why")).Should().Be("Civitai does not take the saved key any more. Create a new one and paste it here.");

        Civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500);
        Do(cut, () => cut.Find(".cv-box").Input(Key + "new"));
        Press(cut, "Save and go on");

        Until(cut, () => Buzz(cut).Should().Be("500 blue Buzz"));
    }

    [Fact]
    public async Task AKeyThatIsRemovedMeanwhile_IsAskedFor()
    {
        var cut = await OpenAsync();
        Civitai.Forget();

        await Keys.RemoveAsync(ApiKeyKind.Civitai);

        Until(cut, () => cut.FindAll(".cv-key").Should().NotBeEmpty());
        cut.FindAll(".cv-why").Should().BeEmpty();
        Civitai.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task SettingsThatCannotBeRead_AreSaid()
    {
        var cut = Page();
        Settings.LoadError = new IOException("The file is in use.");
        Press(cut, "Train at Civitai…");

        Until(cut, () => Text(cut.Find(".dlg [role=alert]")).Should().Be("The settings could not be read: The file is in use."));
        Settings.LoadError = null;
        await Keys.SaveAsync(ApiKeyKind.Civitai, Key);
        Until(cut, () => cut.FindAll(".cv-cols").Should().NotBeEmpty());
    }

    // Review round 2: the second look ended the first one, and then itself, without a word.
    [Fact]
    public void BackWhileTheKeyIsLookedFor_TheWindowDoesNotStayEmpty()
    {
        var gate = new TaskCompletionSource<ApiKeyState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var keys = new Mock<IApiKeys>();
        keys.Setup(k => k.GetStateAsync(ApiKeyKind.Civitai, It.IsAny<CancellationToken>())).Returns(gate.Task);
        KeysInstead = keys.Object;
        var cut = Page();
        Press(cut, "Train at Civitai…");
        Until(cut, () => Text(cut.Find(".cv-window")).Should().Contain("Looking for your key"));

        Services.GetRequiredService<WindowFocus>().RaiseReturned();
        gate.SetResult(ApiKeyState.Unread);

        Until(cut, () => Text(cut.Find(".dlg [role=alert]")).Should().StartWith("Your settings cannot be read right now"));
    }

    // What the real settings answer for a file another program holds: no error, and nothing in it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsAnotherProgramHolds_AreNotNoKey(bool isBack)
    {
        await Keys.SaveAsync(ApiKeyKind.Civitai, Key);
        var cut = Page();
        Settings.IsUnread = true;
        Press(cut, "Train at Civitai…");

        Until(cut, () => Text(cut.Find(".dlg [role=alert]")).Should().Be("Your settings cannot be read right now, so Studio does not know your key."));
        cut.FindAll(".cv-key").Should().BeEmpty();
        Settings.IsUnread = false;
        if (isBack) Services.GetRequiredService<WindowFocus>().RaiseReturned();
        else Press(cut, "Try again");

        Until(cut, () => Buzz(cut).Should().Be("500 blue Buzz"));
    }

    [Fact]
    public async Task AKeyThatIsGoneWithoutAWord_IsNoRefusedKey()
    {
        // Another Studio has removed it.
        var cut = await OpenAsync();
        Settings.Settings = new StudioSettings(UpdateChannel.Stable);
        Civitai.Price = (_, _) => new PriceAnswer(PriceState.NoKey);
        Type(cut, ".cv-steps", "3000");

        Until(cut, () => cut.FindAll(".cv-key").Should().NotBeEmpty());
        cut.FindAll(".cv-why").Should().BeEmpty("Civitai was not asked, so it has refused nothing");
    }

    // He has made the key in the browser, and comes back to save it.
    [Theory]
    [InlineData(null)]
    [InlineData(Key)]
    public async Task BackOnTheKeyPage_WhatWasTypedStays(string? refused)
    {
        Civitai.Price = (_, _) => new PriceAnswer(PriceState.KeyRefused, Status: 401);
        if (refused is not null) await Keys.SaveAsync(ApiKeyKind.Civitai, refused);
        var cut = Page();
        Press(cut, "Train at Civitai…");
        Until(cut, () => cut.FindAll(".cv-box").Should().NotBeEmpty());
        Do(cut, () => cut.Find(".cv-box").Input(Key + "x"));
        var asked = Civitai.Asked.Count;

        Services.GetRequiredService<WindowFocus>().RaiseReturned();
        await cut.InvokeAsync(() => { });

        cut.Find(".cv-save").HasAttribute("disabled").Should().BeFalse();
        Civitai.Asked.Should().HaveCount(asked);
    }

    // A control that goes off with the focus in it loses it, and Esc would not reach the window any more.
    [Fact]
    public async Task WhileAKeyIsTried_TheFocusKeepsItsPlace()
    {
        var cut = await OpenAsync(key: null);
        Do(cut, () => cut.Find(".cv-box").Input(Key));
        KeyCheck.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(cut, () => cut.Find(".cv-box").KeyDown("Enter"));

        Until(cut, () => Text(cut.Find(".cv-save")).Should().Be("Trying the key…"));
        cut.FindAll(".cv-box:disabled, .cv-save:disabled").Should().BeEmpty();
        cut.Find(".cv-box").HasAttribute("readonly").Should().BeTrue();
        Do(cut, () => cut.Find(".cv-save").Click());
        KeyCheck.Gate.SetResult();

        Until(cut, () => cut.FindAll(".cv-cols").Should().NotBeEmpty());
        KeyCheck.Checked.Should().ContainSingle();
    }

    // ---------- the prices ----------

    [Fact]
    public async Task EachBase_HasItsPriceInTheList()
    {
        var cut = await OpenAsync();

        cut.FindAll(".cv-base optgroup").Select(g => g.GetAttribute("label")).Should().Equal("SDXL family", "Newer models");
        Until(cut, () => Prices(cut).Should().Equal(
            "Illustrious · 500 Buzz", "Pony · 500 Buzz", "SDXL 1.0 · 500 Buzz", "NoobAI · 500 Buzz", "SD 1.5 · 500 Buzz",
            "Z-Image Turbo · 1,000 Buzz", "FLUX.2 Klein 4b · 500 Buzz", "FLUX.2 Klein 9b · 1,000 Buzz", "FLUX.1 dev · 1,900 Buzz"));
        Buzz(cut).Should().Be("500 blue Buzz");
        (Value(cut, ".cv-steps"), Value(cut, ".cv-saved"), Value(cut, ".cv-trigger"), Value(cut, ".cv-name")).Should().Be(("2000", "10", "sks", "Robot_V1"));
        (Value(cut, ".cv-rate"), Value(cut, ".cv-dim"), Value(cut, ".cv-batch")).Should().Be(("0.0005", "32", "4"));
        Value(cut, ".cv-prompts").Should().Be("sks, a harbour at night\nsks, a red car in the rain");
        (Fact(cut, "LoRAs you get"), Fact(cut, "Each picture is seen")).Should().Be(("10", "about 2,667×"));
        Civitai.Asked.Should().OnlyContain(a => a.Run.Pictures == 3 && a.Run.Prompts == 2);
    }

    [Fact]
    public async Task AnotherBase_CostsWhatTheListSaid()
    {
        var cut = await OpenAsync();
        Until(cut, () => Prices(cut).Should().NotContain(p => p.Contains("asking")));
        Civitai.Forget();

        Choose(cut, "flux1-dev");

        Buzz(cut).Should().Be("1,900 blue Buzz");
        (Value(cut, ".cv-saved"), Value(cut, ".cv-rate"), Value(cut, ".cv-batch")).Should().Be(("5", "0.0005", "1"));
        Civitai.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task TheUsersOwnNumberOfLoras_StaysForEveryBase()
    {
        var cut = await OpenAsync();
        Type(cut, ".cv-saved", "7");
        Type(cut, ".cv-dim", "64");

        Until(cut, () => Civitai.Asked.Count(a => a.Run.Saved == 7).Should().BeGreaterThanOrEqualTo(9));
        Choose(cut, "flux1-dev");

        (Value(cut, ".cv-saved"), Value(cut, ".cv-dim")).Should().Be(("7", "32"), "the size belongs to a base model");
        Buzz(cut).Should().Be("1,900 blue Buzz");
    }

    [Fact]
    public async Task OtherSteps_ShowNoOldPrice()
    {
        var cut = await OpenAsync();
        Until(cut, () => Buzz(cut).Should().Be("500 blue Buzz"));
        Civitai.Forget();

        Do(cut, () => cut.Find(".cv-steps").Input("40"));
        Do(cut, () => cut.Find(".cv-steps").Input("4000"));

        Buzz(cut).Should().Be("Asking Civitai…");
        Prices(cut).Should().OnlyContain(p => p.EndsWith("· asking…"));
        Civitai.Asked.Should().BeEmpty();
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        Until(cut, () => Buzz(cut).Should().Be("1,000 blue Buzz"));
        Civitai.Asked.Should().HaveCount(9).And.OnlyContain(a => a.Run.Steps == 4000);
        Fact(cut, "Each picture is seen").Should().Be("about 5,333×");
    }

    [Theory]
    [InlineData(".cv-steps", "0", "The steps are a whole number from 1 to 10,000.")]
    [InlineData(".cv-steps", "", "The steps are a whole number from 1 to 10,000.")]
    [InlineData(".cv-steps", "10001", "The steps are a whole number from 1 to 10,000.")]
    [InlineData(".cv-steps", "1.5", "The steps are a whole number from 1 to 10,000.")]
    [InlineData(".cv-steps", "5", "There cannot be more saved LoRAs than steps.")]
    [InlineData(".cv-saved", "21", "The saved LoRAs are a whole number from 1 to 20.")]
    [InlineData(".cv-rate", "0", "The learning rate is a number above 0 and below 0.1.")]
    [InlineData(".cv-rate", "0.1", "The learning rate is a number above 0 and below 0.1.")]
    [InlineData(".cv-rate", "NaN", "The learning rate is a number above 0 and below 0.1.")]
    [InlineData(".cv-dim", "257", "The size is a whole number from 1 to 256.")]
    [InlineData(".cv-batch", "5", "With Illustrious, 1 to 4 pictures go into one step.")]
    public async Task NumbersNobodyCanTrainWith_AreNotAskedFor(string css, string typed, string said)
    {
        var cut = await OpenAsync();
        Until(cut, () => Buzz(cut).Should().Be("500 blue Buzz"));
        Civitai.Forget();

        Type(cut, css, typed);

        Sum(cut).Should().Be(said);
        Buzz(cut).Should().Be("No price");
        Civitai.Asked.Should().BeEmpty();
        Said(cut, "blue").Enough.Should().BeEmpty();
    }

    [Fact]
    public async Task ABaseWithoutAPrice_SaysSo()
    {
        Civitai.Price = (run, _) => run.Base.Id switch
        {
            "sd15" => new PriceAnswer(PriceState.Refused, Said: "This model is offline.", Status: 400),
            "pony" => new PriceAnswer(PriceState.NotReachable),
            _ => FakeCivitaiTraining.Priced(500),
        };
        var cut = await OpenAsync();
        Until(cut, () => Prices(cut).Should().Contain(["Illustrious · 500 Buzz", "Pony · no price", "SD 1.5 · refused by Civitai"]));

        Choose(cut, "sd15");
        (Buzz(cut), Text(cut.Find(".cv-source"))).Should().Be(("No price", "Civitai says: “This model is offline.”"));
        cut.Find(".cv-source").GetAttribute("title").Should().Be("Civitai says: “This model is offline.”", "a long one is cut");
        cut.Find(".cv-head + .cv-source").Should().NotBeNull("at the end of the panel it was out of view in a low window");

        Choose(cut, "pony");
        (Buzz(cut), Text(cut.Find(".cv-source"))).Should().Be(("No price", "Civitai does not answer right now."));
        Sum(cut).Should().Be("Civitai gives no price for this training right now.");
        Civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500);
        Press(cut, "Try again");
        Until(cut, () => Buzz(cut).Should().Be("500 blue Buzz"));
    }

    [Theory]
    [InlineData(PriceState.Refused, 400, "Civitai says: “No.”")]
    [InlineData(PriceState.NotReachable, 429, "Civitai asks to wait a moment before it gives more prices.")]
    [InlineData(PriceState.Unreadable, 200, "There was no price in Civitai's answer.")]
    [InlineData(PriceState.KeyUnread, null, "Your key could not be read right now.")]
    public async Task WhyThereIsNoPrice(PriceState state, int? status, string said)
    {
        Civitai.Price = (_, _) => new PriceAnswer(state, Said: state == PriceState.Refused ? "No." : null, Status: status);

        var cut = await OpenAsync();

        Until(cut, () => Text(cut.Find(".cv-source")).Should().Be(said));
        cut.FindAll(".cv-head button").Select(Text).Should().Equal("Try again");
    }

    [Fact]
    public async Task TooLittleInPlaceOfAPrice_IsSaid()
    {
        Civitai.Price = (_, _) => new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402);

        var cut = await OpenAsync();

        Until(cut, () => Text(cut.Find(".cv-source")).Should().Be("You have too little of this Buzz, so Civitai names no price."));
        Sum(cut).Should().Be("You have too little blue Buzz. Choose another kind, or fewer steps.");
        Prices(cut).Should().OnlyContain(p => p.EndsWith("· no price"));
    }

    // Review round 3: the panel said "too little", the line below "does not take this training as it is set".
    [Fact]
    public async Task TooLittleInPlaceOfAPrice_IsSaidAlsoWhileItIsAskedAgain()
    {
        Civitai.Price = (_, _) => new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402);
        var cut = await OpenAsync();
        Until(cut, () => Sum(cut).Should().StartWith("You have too little"));
        Civitai.IsHeld = true;

        Services.GetRequiredService<WindowFocus>().RaiseReturned();
        Until(cut, () => Civitai.BalanceAsked.Should().Be(2));
        await cut.InvokeAsync(() => { });

        Sum(cut).Should().Be("You have too little blue Buzz. Choose another kind, or fewer steps.");
    }

    [Fact]
    public async Task AKindCivitaiDoesNotTake_SaysSo()
    {
        Civitai.Price = (_, kind) => kind == BuzzKind.Green ? new PriceAnswer(PriceState.Refused, Said: "No.", Status: 400) : FakeCivitaiTraining.Priced(500);
        var cut = await OpenAsync();
        foreach (var kind in new[] { "green", "blue" }) Do(cut, () => Kind(cut, kind).QuerySelector("input")!.Change(kind));

        Until(cut, () => Said(cut, "green").Enough.Should().Be("Civitai does not take it for this training"));
        Buzz(cut).Should().Be("500 blue Buzz");
    }

    [Fact]
    public async Task CivitaisWords_AreNoMarkup()
    {
        Civitai.Price = (_, _) => new PriceAnswer(PriceState.Refused, Said: "<img src=x onerror=alert(1)>", Status: 400);

        var cut = await OpenAsync();

        Until(cut, () => Text(cut.Find(".cv-source")).Should().Contain("<img src=x"));
        cut.FindAll(".cv-source img").Should().BeEmpty();
    }

    // ---------- the Buzz ----------

    [Fact]
    public async Task EachKind_SaysWhereItComesFromAndWhetherItIsEnough()
    {
        Civitai.Balance = () => new(4000, 1200, 500);
        var cut = await OpenAsync();
        Type(cut, ".cv-steps", "8000");
        Until(cut, () => Buzz(cut).Should().Be("2,000 blue Buzz"));

        Said(cut, "blue").Should().Be(("You have 4,000", "Enough. 2,000 left afterwards", "Earned on Civitai, cannot be bought"));
        Said(cut, "green").Should().Be(("You have 1,200", "800 too little for this training", "Bought by card, not for mature pictures"));
        Said(cut, "yellow").Should().Be(("You have 500", "1,500 too little for this training", "Bought with crypto"));
        Sum(cut).Should().Be("Nothing has been sent or paid yet.");
        Fact(cut, "In dollars").Should().Be("none, it is earned");
        cut.FindAll(".cv-not-told").Should().BeEmpty();

        Do(cut, () => Kind(cut, "yellow").QuerySelector("input")!.Change("yellow"));

        Until(cut, () => Buzz(cut).Should().Be("2,000 yellow Buzz"));
        Fact(cut, "In dollars").Should().Be("about $2.00");
        Sum(cut).Should().Be("You have too little yellow Buzz. Choose another kind, or fewer steps.");
        cut.Find(".dlg-sum").ClassList.Should().Contain("warn");
    }

    [Fact]
    public async Task ABalanceThatIsNotTold_IsSaid_AndThePriceSaysWhetherItIsEnough()
    {
        Civitai.Balance = () => BuzzBalance.Unknown;
        Civitai.Price = (_, kind) => FakeCivitaiTraining.Priced(500, kind != BuzzKind.Green);

        var cut = await OpenAsync();

        Until(cut, () => Said(cut, "yellow").Enough.Should().Be("Too little for this training"));
        Said(cut, "blue").Should().Be(("Amount not told", "Too little for this training", "Earned on Civitai, cannot be bought"));
        Said(cut, "green").Enough.Should().Be("Enough for this training");
        Text(cut.Find(".cv-not-told")).Should().Be("Civitai does not tell Studio how much you have. See it on Civitai");
        Press(cut, "See it on Civitai");
        Shell.OpenedUrls.Should().Equal("https://civitai.com/user/buzz-dashboard");
        Sum(cut).Should().Be("You have too little blue Buzz. Choose another kind, or fewer steps.");
    }

    [Fact]
    public async Task CivitaisNo_IsShownAlsoWhereTheNumberIsEnough()
    {
        Civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: true);

        var cut = await OpenAsync();

        Until(cut, () => Said(cut, "blue").Should().Be(("You have 600", "Civitai says: too little for this training", "Earned on Civitai, cannot be bought")));
        Said(cut, "green").Enough.Should().Be("Enough. 700 left afterwards");
        cut.Find(".dlg-sum").ClassList.Should().Contain("warn");
    }

    [Fact]
    public async Task AnNsfwSet_CannotBePaidWithGreen()
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "1": true }, "IsNsfw": true }""");

        var cut = await OpenAsync();

        Kind(cut, "green").QuerySelector("input")!.HasAttribute("disabled").Should().BeTrue();
        Until(cut, () => Said(cut, "yellow").Enough.Should().StartWith("Enough"));
        Said(cut, "green").Should().Be(("You have 1,200", "", "Not for this set: it is marked NSFW"), "that it would be enough is of no use");
        Kind(cut, "yellow").QuerySelector("input")!.HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task BackInTheWindow_TheBuzzIsAskedForAgain()
    {
        Civitai.Balance = () => new(0, 0, 0);
        var cut = await OpenAsync();
        Until(cut, () => Said(cut, "blue").Have.Should().Be("You have 0"));
        Civitai.Balance = () => new(9000, 0, 0);

        Services.GetRequiredService<WindowFocus>().RaiseReturned();

        Until(cut, () => Said(cut, "blue").Should().Be(("You have 9,000", "Enough. 8,500 left afterwards", "Earned on Civitai, cannot be bought")));
    }

    // ---------- what speaks against the set ----------

    [Fact]
    public async Task TheCaptions_FitTheBaseOrNot()
    {
        var cut = await OpenAsync();
        Text(cut.Find(".cv-fit")).Should().Be("Illustrious learns best from tags. Your captions are whole sentences. Write them as tags…");
        cut.Find(".cv-fit").ClassList.Should().NotContain("fits");

        Choose(cut, "flux1-dev");

        Text(cut.Find(".cv-fit")).Should().Be("FLUX.1 dev learns best from whole sentences. Your captions are whole sentences, so they fit.");
        cut.Find(".cv-fit").ClassList.Should().Contain("fits");
    }

    [Fact]
    public async Task WriteThemAsTags_OpensTheCaptionDialogWithTags()
    {
        TheEngine.Current = EngineStates.Ready();
        var cut = await OpenAsync();

        Press(cut, "Write them as tags…");

        Until(cut, () => cut.FindAll(".dlg .cw-form").Should().NotBeEmpty());
        cut.FindAll(".cv-window").Should().BeEmpty();
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("step=captions");
        CaptionAsk.Of(Value(cut, ".cw-instruction"))!.Form.Should().Be(CaptionForm.Tags);
        Text(cut.Find(".dlg-go")).Should().Be("Write 3 captions", "every picture has one, and they are to be others");
    }

    [Theory]
    [InlineData("none", "The engine is not set up yet. “Write captions…” at the side leads on from there.", "Write captions…")]
    [InlineData("gone", "The engine cannot write captions right now. The side of this page says why.", "The engine's folder cannot be found.")]
    [InlineData("cannot run", "The engine cannot write captions right now. The side of this page says why.", "Not possible on this PC")]
    public async Task WithoutAnEngine_TheCaptionsStepSaysWhatToDo(string engine, string said, string side)
    {
        TheEngine.Current = engine switch { "none" => EngineStates.None, "gone" => EngineStates.Gone, _ => EngineStates.CannotRun };
        var cut = await OpenAsync();

        Press(cut, "Write them as tags…");

        Until(cut, () => cut.FindAll(".cv-window").Should().BeEmpty());
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("step=captions");
        cut.FindAll(".dlg").Should().BeEmpty();
        Until(cut, () => cut.Find(".toast").TextContent.Should().Be(said));
        Text(cut.Find(".cw-block")).Should().Contain(side);
    }

    [Fact]
    public async Task WhatStaysHere_IsSaid()
    {
        Fixture.Write(@"Robot\V1\walk.mp4");
        Fixture.Write(@"Robot\V1\.ratings.json", """{ "version": 1, "ratings": { "beach.png": "Rejected" } }""");

        var cut = await OpenAsync();

        Text(cut.Find(".cv-set")).Should().Be("2 pictures for the training. 1 video and 1 file rated Trash stay here.");
        Until(cut, () => Civitai.Asked.Should().NotBeEmpty());
        Civitai.Asked.Should().OnlyContain(a => a.Run.Pictures == 2);
    }

    // FLUX.1 dev saves 5, the SDXL family 10.
    [Fact]
    public async Task MoreSavedThanSteps_IsNotAskedForInTheListEither()
    {
        var cut = await OpenAsync();
        Choose(cut, "flux1-dev");
        Civitai.Forget();
        Type(cut, ".cv-steps", "7");

        Until(cut, () => Civitai.Asked.Should().NotBeEmpty());
        Until(cut, () => Prices(cut).Should().NotContain(p => p.Contains("asking")));
        Civitai.Asked.Should().OnlyContain(a => a.Run.Saved <= a.Run.Steps);
        Prices(cut).Should().Contain("SDXL 1.0", "nobody can train it with 7 steps");
    }

    [Fact]
    public async Task WithoutAPicture_ThereIsNoPrice()
    {
        foreach (var name in new[] { "harbour", "beach", "street" }) File.Delete(Path.Combine(Folder, name + ".png"));
        Fixture.Write(@"Robot\V1\walk.mp4");

        var cut = await OpenAsync();

        (Buzz(cut), Fact(cut, "Each picture is seen")).Should().Be(("No price", "–"));
        Text(cut.Find(".cv-set")).Should().Be("There is no picture to train with.");
        Civitai.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task ACaptionThatIsTooLong_IsSaidBeforeTheMoney()
    {
        Fixture.Write(@"Robot\V1\beach.txt", new string('x', 9000));

        var cut = await OpenAsync();

        Text(cut.Find(".cv-set")).Should().Be("The caption of beach.png is longer than the 8,192 characters Civitai takes.");
        Sum(cut).Should().Be("Civitai would not take this set. The top of the window says why.");
    }

    // ---------- the window ----------

    [Fact]
    public async Task NothingCanBeStarted_AndTheWindowSaysSo()
    {
        var cut = await OpenAsync();

        Text(cut.Find(".dlg-go")).Should().Be("Next: what is sent");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
        Text(cut.Find(".cv-not-yet")).Should().Be("Studio shows you the price, but it cannot start a training at Civitai yet. Open Civitai's trainer");
        cut.FindAll(".cv-strip li").Select(Text).Should().Equal("1. Settings and price", "2. What is sent", "3. Upload", "4. Pay and start");
        Press(cut, "Open Civitai's trainer");
        Shell.OpenedUrls.Should().Equal("https://civitai.com/models/train");

        Press(cut, "Cancel");
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public async Task TheTestPrompts_FollowTheTriggerWordUntilTheyAreTheUsers()
    {
        var cut = await OpenAsync();
        Type(cut, ".cv-trigger", "zzz");
        Value(cut, ".cv-prompts").Should().Be("zzz, a harbour at night\nzzz, a red car in the rain");

        Type(cut, ".cv-prompts", "zzz at the sea\n\n  \nzzz asleep\nzzz awake");
        Type(cut, ".cv-trigger", "");

        Value(cut, ".cv-prompts").Should().StartWith("zzz at the sea");
        Until(cut, () => Civitai.Asked[^1].Run.Prompts.Should().Be(3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Key)]
    public async Task EveryChoice_SaysWhatItIs(string? key)
    {
        var cut = await OpenAsync(key);

        var choices = cut.FindAll(".cv-window :is(input, select, textarea, button, summary)");
        choices.Should().HaveCountGreaterThan(2);
        // Its own, or that of the label around it: the whole panel has one too, and that says nothing of a choice in it.
        foreach (var choice in choices) (choice.GetAttribute("title") ?? choice.Closest("label")?.GetAttribute("title")).Should().NotBeNullOrWhiteSpace(choice.OuterHtml);
    }

    [Fact]
    public async Task AClosedWindow_AsksNothingMore()
    {
        var cut = await OpenAsync();
        Do(cut, () => cut.Find(".cv-steps").Input("4000"));
        Press(cut, "Cancel");
        Civitai.Forget();
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        var asked = Civitai.BalanceAsked;

        Services.GetRequiredService<WindowFocus>().RaiseReturned();
        await Keys.SaveAsync(ApiKeyKind.Civitai, Key + "2");

        Civitai.Asked.Should().BeEmpty();
        Civitai.BalanceAsked.Should().Be(asked);
    }

    // ---------- what leaves the PC ----------

    [Fact]
    public async Task NoPictureNameCaptionOrPrompt_IsInAnyRequest()
    {
        var server = new Server();
        CivitaiInstead = sp => new CivitaiTrainingClient(new HttpClient(server), new CivitaiKeyToken(sp.GetRequiredService<IApiKeys>()), _clock);
        var cut = await OpenAsync();
        Type(cut, ".cv-name", "My secret lighthouse");
        Type(cut, ".cv-trigger", "lghths");
        Type(cut, ".cv-prompts", "lghths, a secret garden");
        foreach (var of in TrainingBases.All) Choose(cut, of.Id);
        foreach (var kind in new[] { "green", "yellow", "blue" }) Do(cut, () => Kind(cut, kind).QuerySelector("input")!.Change(kind));
        Until(cut, () => Buzz(cut).Should().Be("500 blue Buzz"));

        var asked = server.Asked;
        asked.Count(a => a.Method == HttpMethod.Post).Should().BeGreaterThanOrEqualTo(11);
        asked.Should().OnlyContain(a => a.Method == HttpMethod.Get ? a.Address == "https://civitai.com/api/trpc/buzz.getBuzzAccount" : a.Address == "https://orchestration.civitai.com/v2/consumer/workflows?whatif=true");
        asked.Should().OnlyContain(a => a.Key == Key);
        foreach (var body in asked.Select(a => a.Body))
        {
            body.Should().NotContainAny("externalId", "Robot", "harbour", "beach", "street", "stands", "sks", "secret", "lighthouse", "lghths", Key, Environment.UserName);
            body.Should().NotContain(Path.GetFileName(Fixture.Root.TrimEnd(Path.DirectorySeparatorChar)), "JSON writes the whole path with two backslashes each");
        }
    }

    private sealed class Server : HttpMessageHandler
    {
        private readonly List<(HttpMethod Method, string Address, string? Key, string Body)> _asked = [];

        public IReadOnlyList<(HttpMethod Method, string Address, string? Key, string Body)> Asked
        {
            get { lock (_asked) return [.. _asked]; }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (_asked) _asked.Add((request.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter, body));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.Method == HttpMethod.Get ? """{"result":{"data":{"json":{"blue":600,"green":1200,"yellow":3500}}}}""" : """{"cost":{"total":500}}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    // Both windows hear keys: Esc must close the upper one alone (#201).
    [Fact]
    public async Task TheHelpWithTheTriggerWord_LiesOverTheWindow()
    {
        var cut = await OpenAsync();

        Press(cut, "Do I need one?");
        cut.FindAll(".dlg").Should().HaveCount(2);
        cut.FindAll(".dlg .dlg").Should().BeEmpty("the keys of the inner one would reach both");
        Do(cut, () => cut.FindAll(".dlg")[1].KeyDown("Escape"));
        cut.FindAll(".dlg").Should().ContainSingle();

        Press(cut, "Do I need one?");
        Do(cut, () => cut.Find(".tw-word").Input("lenavaro"));
        Do(cut, () => cut.FindAll(".dlg-go")[^1].Click());

        cut.FindAll(".dlg").Should().ContainSingle();
        cut.Find(".cv-trigger").GetAttribute("value").Should().Be("lenavaro");
    }

    // The help opens as it was left, and speaks of what this LoRA learns (#201).
    [Fact]
    public async Task TheHelp_KnowsThatThereIsNoWord_AndWhatTheLoraLearns()
    {
        CheckFile.Change(Folder, r => r with { Settings = r.Settings with { Kind = LoraKind.Concept, Trigger = "" } });
        var cut = await OpenAsync();

        Do(cut, () => cut.Find(".tw-link").Click());
        cut.Find(".tw-three").TextContent.Should().Contain("It may turn up in pictures that do not ask for it.", "it is a concept");
        cut.Find(".tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue("the check knows it");
        Do(cut, () => cut.Find(".tw-opt input[value=None]").Change("None"));
        Do(cut, () => cut.FindAll(".dlg-go")[^1].Click());
        Do(cut, () => cut.Find(".tw-link").Click());

        cut.Find(".tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue();
    }
}
