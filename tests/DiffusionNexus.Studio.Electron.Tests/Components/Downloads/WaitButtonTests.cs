using Bunit;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Waitlist;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DiffusionNexus.Studio.Electron.Tests.Support.FakeWaitlist;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Downloads;

/// <summary>"Wait 3 days" / "On the waitlist" (#47): the one button every page offers for an early-access LoRA.</summary>
public sealed class WaitButtonTests : BunitContext
{
    private readonly FakeWaitlist _waitlist = new();
    private readonly FixedClock _clock = new(Now);

    public WaitButtonTests()
    {
        Services.AddSingleton<IWaitlist>(_waitlist);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddScoped<DownloadsPanelState>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    /// <summary>A clock the test moves.</summary>
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private DownloadsPanelState Panel => Services.GetRequiredService<DownloadsPanelState>();

    private static VersionOffer EarlyAccess(DateTimeOffset? freeAt) =>
        new(104, "V4", "Krea 2", 100 * 1024 * 1024, OfferState.EarlyAccess, freeAt, "v4.safetensors");

    private static ModelOffer Offer(VersionOffer version, string type = "LORA") =>
        new(2833924, "Mihaila Krea", "kestinek", type, "Character", false, null, "https://image.civitai.com/x/safe.jpeg", [version], version.VersionId,
            type is "LORA");

    private IRenderedComponent<WaitButton> RenderButton(VersionOffer version, string type = "LORA", Action<WaitlistEntry>? added = null) =>
        Render<WaitButton>(p => p
            .Add(b => b.Offer, Offer(version, type))
            .Add(b => b.Version, version)
            .Add(b => b.Class, "text-button")
            .Add(b => b.OnAdded, e => added?.Invoke(e)));

    [Fact]
    public void ReadsWaitWithTheTimeLeft()
    {
        var button = RenderButton(EarlyAccess(Now.AddDays(2).AddHours(5))).Find("button");

        button.TextContent.Should().Be("Wait 3 days");
        button.GetAttribute("title").Should().Be("Put it on the waitlist. Studio says when it is free.");
        button.ClassList.Should().Contain("text-button");
    }

    [Fact]
    public void WithoutADate_ReadsWait()
    {
        RenderButton(EarlyAccess(null)).Find("button").TextContent.Should().Be("Wait");
    }

    [Fact]
    public void AClick_AddsTheVersion_AndReadsOnTheWaitlist()
    {
        WaitlistEntry? added = null;
        var cut = RenderButton(EarlyAccess(Now.AddDays(3)), added: e => added = e);

        cut.Find("button").Click();

        _waitlist.Adds.Should().ContainSingle().Which.VersionId.Should().Be(104);
        added!.VersionId.Should().Be(104);
        cut.WaitForAssertion(() => cut.Find("button").TextContent.Should().Be("On the waitlist"));
        Panel.IsOpen.Should().BeFalse("adding opens nothing");
    }

    [Fact]
    public void AnAddThatIsNotAdded_CallsNobody()
    {
        _waitlist.AddAnswer = WaitlistAdd.AlreadyThere;
        var called = false;
        var cut = RenderButton(EarlyAccess(Now.AddDays(3)), added: _ => called = true);

        cut.Find("button").Click();

        called.Should().BeFalse();
    }

    [Fact]
    public void OnTheList_AClickOpensTheTab()
    {
        _waitlist.Current = new WaitlistSnapshot([Entry(104, freeAt: Now.AddDays(3))], false, null);
        var cut = RenderButton(EarlyAccess(Now.AddDays(3)));

        cut.Find("button").TextContent.Should().Be("On the waitlist");
        cut.Find("button").Click();

        Panel.IsOpen.Should().BeTrue();
        Panel.Tab.Should().Be(DownloadsPanelState.Waitlist);
        _waitlist.Adds.Should().BeEmpty();
    }

    [Fact]
    public void ARemovalElsewhere_TurnsItBack()
    {
        _waitlist.Current = new WaitlistSnapshot([Entry(104, freeAt: Now.AddDays(3))], false, null);
        var cut = RenderButton(EarlyAccess(Now.AddDays(3)));
        cut.Find("button").TextContent.Should().Be("On the waitlist");

        // Removed in the panel, or in another window.
        cut.InvokeAsync(() => _waitlist.RemoveAsync(104));

        cut.WaitForAssertion(() => cut.Find("button").TextContent.Should().Be("Wait 3 days"));
    }

    [Fact]
    public void ItCountsDown_OnTheWaitlistsTick_ForAVersionNotOnTheList()
    {
        // Review round 2: the time shows only for a version that is not on the list, so Changed (which follows the list's
        // entries) never comes for it; the clock's every tick (Ticked) does.
        var cut = RenderButton(EarlyAccess(Now.AddHours(5)));
        cut.Find("button").TextContent.Should().Be("Wait 5 hours");
        _waitlist.Current.Has(104).Should().BeFalse();

        _clock.Now = Now.AddHours(4);
        cut.InvokeAsync(_waitlist.RaiseTicked);

        cut.WaitForAssertion(() => cut.Find("button").TextContent.Should().Be("Wait 1 hour"));
    }

    [Fact]
    public void AModelThatIsNotALora_GetsNone()
    {
        RenderButton(EarlyAccess(Now.AddDays(3)), type: "Checkpoint").FindAll("button").Should().BeEmpty();
    }

    [Fact]
    public void AVersionForSaleForGood_GetsNone()
    {
        var paid = EarlyAccess(null) with { State = OfferState.Paid };

        RenderButton(paid).FindAll("button").Should().BeEmpty();
    }

    [Fact]
    public async Task ItLetsGoOfTheWaitlist_WhenDisposed()
    {
        RenderButton(EarlyAccess(Now.AddDays(3)));
        _waitlist.Listeners.Should().Be(1);

        _waitlist.TickListeners.Should().Be(1);

        await DisposeComponentsAsync();

        _waitlist.Listeners.Should().Be(0);
        _waitlist.TickListeners.Should().Be(0);
    }
}
