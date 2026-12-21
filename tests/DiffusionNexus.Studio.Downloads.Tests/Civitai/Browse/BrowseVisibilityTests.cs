using System.Text.Json;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse.BrowseModels;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse;

/// <summary>
/// What the "Show" ticks and the content mode hide, and the numbers the page says. The old app's
/// <c>CivitaiBrowserResultVisibilityFilterTests</c>, rewritten for <see cref="BrowseVisibility"/>: each tick hides exactly
/// what its badge marks, and Early access and Paid never stack.
/// </summary>
public sealed class BrowseVisibilityTests
{
    private static InstalledLoras Installed(params int[] versionIds) => new(versionIds.ToHashSet(), new HashSet<string>(StringComparer.Ordinal));

    private static BrowseView View(
        IReadOnlyList<CivitaiModel> models,
        BrowseFilter? filter = null,
        ContentMode mode = ContentMode.Nsfw,
        InstalledLoras? installed = null,
        bool isLink = false,
        string text = "",
        bool isAddress = false) =>
        BrowseVisibility.View(models, filter ?? BrowseFilter.Default, mode, installed ?? InstalledLoras.None, hasMore: false, isLink, unreadable: 0, problem: null, text, isAddress: isAddress);

    private static int[] Ids(BrowseView view) => [.. view.Visible.Select(r => r.Model.Id)];

    [Fact]
    public void AllTicked_HidesNothing()
    {
        var view = View([Model(1), Model(2, earlyAccess: true), Model(3, paid: true), Model(4)], installed: Installed(40));

        Ids(view).Should().Equal(1, 2, 3, 4);
        view.Counts.Should().Be(new BrowseCounts(4, 0, 0, 0));
    }

    [Fact]
    public void UntickingShowInstalled_HidesOnlyInstalledCards()
    {
        var view = View([Model(1), Model(2)], BrowseFilter.Default with { ShowInstalled = false }, installed: Installed(20));

        Ids(view).Should().Equal(1);
        view.Counts.HiddenByFilter.Should().Be(1);
    }

    [Fact]
    public void Installed_IsJudgedByTheNewestVersion()
    {
        var older = Model(1);
        var model = older with
        {
            ModelVersions = [older.ModelVersions[0] with { Id = 11, PublishedAt = DateTimeOffset.Parse("2026-06-01T00:00:00Z") }, older.ModelVersions[0]],
        };

        var view = View([model], BrowseFilter.Default with { ShowInstalled = false }, installed: Installed(10));

        view.Visible.Should().ContainSingle("an older version installed is no reason to hide the newer one")
            .Which.IsInstalled.Should().BeFalse();
    }

    [Fact]
    public void Installed_IsAlsoKnownByTheFilesHash()
    {
        var model = Model(1);
        var installed = new InstalledLoras(new HashSet<int>(), new HashSet<string>([$"{1:D64}"], StringComparer.Ordinal));

        View([model], installed: installed).Visible[0].IsInstalled.Should().BeTrue();
    }

    [Fact]
    public void AModelCard_IsJudgedByTheFilesItsPageTypeLists()
    {
        // Review round 1 of #54: a Checkpoint page lists no VAE file, so its version's own file is the checkpoint even when
        // Civitai marks the VAE primary. Its finished download makes the card Installed; judged as a VAE page the VAE would
        // be the own file, and the card would offer the checkpoint again.
        var page = JsonSerializer.Deserialize<CivitaiModel>("""
            {"id":61,"name":"Primary VAE","type":"Checkpoint","nsfw":false,"creator":{"username":"u"},"tags":[],"modelVersions":[
              {"id":610,"name":"v1","baseModel":"SDXL 1.0","publishedAt":"2026-09-21T14:45:31Z","files":[
                {"id":6101,"sizeKB":330000,"name":"x_vae.safetensors","type":"VAE","primary":true,"downloadUrl":"https://civitai.com/api/download/models/610"},
                {"id":6102,"sizeKB":6000000,"name":"x.safetensors","type":"Model","downloadUrl":"https://civitai.com/api/download/models/610?type=Model"}],"images":[]}]}
            """)!;
        var finished = new HashSet<string>(["civitai:file:6102"], StringComparer.Ordinal);

        BrowseVisibility.Judge(page, InstalledLoras.None, isLinked: false, finished)!.IsInstalled.Should().BeTrue();
    }

    [Fact]
    public void UntickingShowEarlyAccess_HidesTheTemporaryCard_NotThePermanentlyPaidCard()
    {
        var view = View([Model(1, earlyAccess: true), Model(2, paid: true)], BrowseFilter.Default with { ShowEarlyAccess = false });

        Ids(view).Should().Equal(2);
    }

    [Fact]
    public void UntickingShowPaid_HidesThePermanentlyPaidCard_NotTheTemporaryEaCard()
    {
        var view = View([Model(1, earlyAccess: true), Model(2, paid: true)], BrowseFilter.Default with { ShowPaid = false });

        Ids(view).Should().Equal(1);
    }

    [Fact]
    public void EarlyAccessAndPaid_NeverStack()
    {
        var both = Model(1, paid: true) with { };
        var version = both.ModelVersions[0] with { EarlyAccessDeadline = Future };
        var result = View([both with { ModelVersions = [version] }]).Visible[0];

        (result.IsPaid, result.IsEarlyAccess).Should().Be((true, false));
    }

    [Fact]
    public void View_HidesByTicks_AndCountsThem()
    {
        var filter = BrowseFilter.Default with { ShowInstalled = false, ShowEarlyAccess = false, ShowPaid = false };

        var view = View([Model(1), Model(2), Model(3, earlyAccess: true), Model(4, paid: true), Model(5)], filter, installed: Installed(20));

        Ids(view).Should().Equal(1, 5);
        view.Counts.Should().Be(new BrowseCounts(Loaded: 5, HiddenByFilter: 3, HiddenBySfw: 0, Unreadable: 0));
    }

    [Fact]
    public void TickingBackShowsThemAgain()
    {
        var models = new[] { Model(1), Model(2) };
        var filter = BrowseFilter.Default with { ShowInstalled = false };

        View(models, filter, installed: Installed(20)).Visible.Should().HaveCount(1);
        View(models, filter.ShowingAll, installed: Installed(20)).Visible.Should().HaveCount(2);
    }

    [Fact]
    public void View_HidesNsfwInSfw_AndCountsThem()
    {
        var models = new[] { Model(1), Model(2, nsfw: true), Model(3, nsfw: true, paid: true) };

        var sfw = View(models, BrowseFilter.Default with { ShowPaid = false }, ContentMode.Sfw);
        var nsfw = View(models, BrowseFilter.Default with { ShowPaid = false }, ContentMode.Nsfw);

        Ids(sfw).Should().Equal(1);
        sfw.Counts.HiddenBySfw.Should().Be(2);
        sfw.Counts.HiddenByFilter.Should().Be(0, "\"Show them\" would not bring back what SFW mode hides, so it is not counted there");
        Ids(nsfw).Should().Equal(1, 2);
        nsfw.Counts.HiddenByFilter.Should().Be(1);
    }

    [Fact]
    public void View_ALink_IgnoresTheTicks_AndTheMode()
    {
        // #63, the owner on 2026-12-21: "The user should be in control of the app." A model the user pasted the link of is
        // shown also in SFW mode (its card shows a safe or a blurred picture); nothing of it is "hidden by SFW mode".
        var filter = BrowseFilter.Default with { ShowInstalled = false, ShowPaid = false };
        var models = new[] { Model(1, paid: true), Model(2, nsfw: true) };

        var view = View(models, filter, ContentMode.Sfw, Installed(10), isLink: true, isAddress: true);

        Ids(view).Should().Equal(1, 2);
        view.Visible.Should().OnlyContain(r => r.IsLinked);
        view.IsLinkLookup.Should().BeTrue();
        view.Counts.HiddenByFilter.Should().Be(0);
        view.Counts.HiddenBySfw.Should().Be(0, "only what is really hidden is counted");
    }

    [Fact]
    public void View_ABareNumber_IgnoresTheTicks_ButNotTheMode()
    {
        // Review round 2 of #63 (G2): the owner's order was "pastes in a link". A typed number is no address: it can find an
        // unrelated model (a model with that id and the model owning that version id), so SFW mode hides and counts as before.
        var filter = BrowseFilter.Default with { ShowInstalled = false, ShowPaid = false };
        var models = new[] { Model(1, paid: true), Model(2, nsfw: true) };

        var view = View(models, filter, ContentMode.Sfw, Installed(10), isLink: true, isAddress: false);

        Ids(view).Should().Equal(1);
        view.Visible.Should().OnlyContain(r => r.IsLinked && !r.IsPastedAddress);
        view.Counts.HiddenByFilter.Should().Be(0, "the ticks still never hide a linked model");
        view.Counts.HiddenBySfw.Should().Be(1);
    }

    // linked, an address, NSFW, mode → shown, shown though NSFW
    public static TheoryData<bool, bool, bool, ContentMode, bool, bool> LinkRule => new()
    {
        { true, true, true, ContentMode.Sfw, true, true },
        { true, true, true, ContentMode.Nsfw, true, false },
        { true, true, false, ContentMode.Sfw, true, false },
        { true, false, true, ContentMode.Sfw, false, false },
        { true, false, true, ContentMode.Nsfw, true, false },
        { true, false, false, ContentMode.Sfw, true, false },
        { false, false, true, ContentMode.Sfw, false, false },
        { false, false, true, ContentMode.Nsfw, true, false },
        { false, false, false, ContentMode.Sfw, true, false },
    };

    [Theory]
    [MemberData(nameof(LinkRule))]
    public void ALinkedNsfwModel_IsShownInSfwMode_ABareNumbersAndATextSearchsAreNot(
        bool linked, bool address, bool nsfw, ContentMode mode, bool shown, bool thoughNsfw)
    {
        var result = BrowseVisibility.Judge(Model(1, nsfw: nsfw), InstalledLoras.None, isLinked: linked, isPastedAddress: address)!;

        result.IsPastedAddress.Should().Be(linked && address);
        BrowseVisibility.IsShown(result, BrowseFilter.Default, mode).Should().Be(shown);
        BrowseVisibility.IsShownThoughNsfw(result, mode).Should().Be(thoughNsfw);

        var view = View([Model(1, nsfw: nsfw)], mode: mode, isLink: linked, isAddress: address);
        Ids(view).Should().Equal(shown ? [1] : []);
        view.Counts.HiddenBySfw.Should().Be(shown ? 0 : 1);
    }

    [Fact]
    public void ATextSearch_CarriesTheNote()
    {
        View([Model(1)], text: "pixel art").Note.Should().Be("With a search text Civitai orders by relevance. The sort order you chose is applied here, to what has loaded.");
        View([Model(1)]).Note.Should().BeNull();
        View([Model(1)], isLink: true, text: "https://civitai.com/models/1").Note.Should().BeNull("a link has no filters to ignore");
    }

    [Fact]
    public void TheSearchsNumbersAndProblem_PassThrough()
    {
        var view = BrowseVisibility.View([Model(1)], BrowseFilter.Default, ContentMode.Nsfw, InstalledLoras.None, hasMore: true, isLink: false, unreadable: 3, problem: "Civitai could not be reached.", text: "");

        view.HasMore.Should().BeTrue();
        view.Counts.Unreadable.Should().Be(3);
        view.Problem.Should().Be("Civitai could not be reached.");
    }

    // ---- The filter itself ----

    [Fact]
    public void TheDefaults_AreTheOldApps()
    {
        BrowseFilter.Default.Should().Be(new BrowseFilter(BrowseTypes.AllLoras, [], BrowseSort.Newest, CivitaiPeriod.AllTime, true, true, true));
    }

    [Fact]
    public void TwoFilters_WithTheSameBaseModels_AreEqual_InAnyOrderAndCase()
    {
        var a = BrowseFilter.Default with { BaseModels = ["Pony", "SDXL 1.0"] };
        var b = BrowseFilter.Default with { BaseModels = ["sdxl 1.0", "Pony"] };

        a.Should().Be(b);
        a.GetHashCode().Should().Be(b.GetHashCode());
        a.Should().NotBe(BrowseFilter.Default with { BaseModels = ["Pony"] });
    }

    [Fact]
    public void AsksTheSame_IgnoresTheTicks()
    {
        BrowseFilter.Default.AsksTheSame(BrowseFilter.Default with { ShowPaid = false }).Should().BeTrue();
        BrowseFilter.Default.AsksTheSame(BrowseFilter.Default with { Sort = BrowseSort.HighestRated }).Should().BeFalse();
        BrowseFilter.Default.AsksTheSame(BrowseFilter.Default with { BaseModels = ["Pony"] }).Should().BeFalse();
    }
}
