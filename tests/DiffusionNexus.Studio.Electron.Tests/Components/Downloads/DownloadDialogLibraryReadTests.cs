using System.Text.Json;
using Bunit;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Downloads;

/// <summary>
/// Review round 2 of #46 (BIG 1): the real offers in the dialog while the open library's read fails (a locked file). A model
/// opens and downloads anyway; a LoRA is refused with a sentence; nothing escapes the dialog's handlers. From the reviewer's
/// scratch tests, turned around.
/// </summary>
public sealed class DownloadDialogLibraryReadTests : BunitContext
{
    private readonly FakeDownloads _downloads = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly Mock<ILoraLibrary> _library = new();
    private int _reads;
    private int _failFrom = int.MaxValue;
    private int? _added;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static readonly CivitaiModel Checkpoint = JsonSerializer.Deserialize<CivitaiModel>("""
        {"id":500,"name":"ZImage Turbo","type":"Checkpoint","nsfw":false,"creator":{"username":"maker"},"tags":[],"modelVersions":[
          {"id":5002,"name":"v2","baseModel":"SDXL 1.0","publishedAt":"2026-11-01T00:00:00Z","files":[
            {"id":50021,"sizeKB":1024,"name":"ZImage fp16.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/5002"}],"images":[]}]}
        """, Json)!;

    private static readonly CivitaiModel Lora = JsonSerializer.Deserialize<CivitaiModel>("""
        {"id":600,"name":"Toy World","type":"LORA","nsfw":false,"creator":{"username":"maker"},"tags":["style"],"modelVersions":[
          {"id":6001,"name":"v1","baseModel":"SDXL 1.0","publishedAt":"2026-11-01T00:00:00Z","files":[
            {"id":60011,"sizeKB":1024,"name":"toy.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/6001"}],"images":[]}]}
        """, Json)!;

    public DownloadDialogLibraryReadTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)], BaseModelFolders = [new(@"X:\Fixture\Models", true, true)] });
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            ++_reads >= _failFrom ? throw new SqliteException("database is locked", 5) : InstalledLoras.None);

        var offers = new CivitaiOffers(new Mock<ICivitaiClient>().Object, _library.Object, _downloads, _settings, new Mock<IApiKeys>().Object);
        Services.AddSingleton<ICivitaiOffers>(offers);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.HuggingFace.IHuggingFaceOffers>(new FakeHuggingFaceOffers());
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<IContentModeService>(new FakeContentModeService { Mode = ContentMode.Nsfw });
        Services.AddSingleton<IDesktopShell>(new FakeDesktopShell());
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IFreeSpace>(new Space());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private sealed class Space : IFreeSpace
    {
        public long? FreeBytes(string folder) => long.MaxValue / 4;
    }

    private ModelOffer Offer(CivitaiModel model) =>
        new CivitaiOffers(new Mock<ICivitaiClient>().Object, new Mock<ILoraLibrary>().Object, _downloads, _settings, new Mock<IApiKeys>().Object)
            .OfferFor(model, InstalledLoras.None);

    private IRenderedComponent<DownloadDialog> Open(CivitaiModel model) =>
        Render<DownloadDialog>(p => p
            .Add(d => d.Ask, new DownloadAsk(null, Offer(model), "Browse"))
            .Add(d => d.OnClose, () => { })
            .Add(d => d.OnAdded, n => { _added = n.Count; }));

    [Fact]
    public void ALockedLibrary_OpensTheModelAnyway()
    {
        _failFrom = 1;

        var cut = Open(Checkpoint);

        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty("a model never depends on the library"));
        cut.FindAll(".dl-note").Should().BeEmpty();
    }

    [Fact]
    public void ALockedLibrary_OnDownload_DoesNotEscapeTheHandler_AndTheModelIsAdded()
    {
        _failFrom = 2; // the opening reads, the click's read fails
        var cut = Open(Checkpoint);
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());

        var click = () => cut.Find(".dlg-go").Click();

        click.Should().NotThrow();
        cut.WaitForAssertion(() => _added.Should().Be(1));
        _downloads.Added.Single().Single().Kind.Should().Be(DownloadKind.Checkpoint);
    }

    [Fact]
    public void ALora_WhoseReadFailsOnDownload_IsRefused_AndNothingIsAdded()
    {
        _failFrom = 2;
        var cut = Open(Lora);
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());

        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => cut.Find(".dl-error").TextContent.Should().Contain("Your library could not be read right now. Try again in a moment."));
        _downloads.Added.Should().BeEmpty();
        _added.Should().BeNull();
    }

    [Fact]
    public void ALora_WhoseReadFailsOnOpening_SaysSo()
    {
        _failFrom = 1;

        var cut = Open(Lora);

        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Should().Be("Your library could not be read right now. Try again in a moment."));
        cut.FindAll(".dlg-go").Should().BeEmpty();
    }

    // ---- Review round 4 of #46 (BIG 1): a Civitai checkpoint of a family whose checkpoints are split ----

    private static readonly CivitaiModel FluxCheckpoint = JsonSerializer.Deserialize<CivitaiModel>("""
        {"id":700,"name":"Flux Unchained","type":"Checkpoint","nsfw":false,"creator":{"username":"maker"},"tags":[],"modelVersions":[
          {"id":7001,"name":"v1","baseModel":"Flux.1 D","publishedAt":"2026-11-01T00:00:00Z","files":[
            {"id":70011,"sizeKB":1024,"name":"fluxUnchained_v1.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/7001"}],"images":[]}]}
        """, Json)!;

    [Fact]
    public void ASplitFamilyCheckpoint_StartsAtChooseWhatItIs()
    {
        var cut = Open(FluxCheckpoint);
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());

        cut.Find(".dl-kind select option").TextContent.Should().Be("Choose what it is…");
        cut.Find(".dl-kind").TextContent.Should().Contain("Studio could not tell what kind of model this is.");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void ASplitFamilyCheckpoint_InTheDialogOfSeveral_CannotBeTicked()
    {
        var cut = Render<DownloadDialog>(p => p
            .Add(d => d.Ask, new DownloadAsk(null, null, "Browse", [Offer(Checkpoint), Offer(FluxCheckpoint)]))
            .Add(d => d.OnClose, () => { }));
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().HaveCount(2));

        var flux = cut.FindAll(".dl-ver")[1];
        flux.QuerySelector("input")!.HasAttribute("disabled").Should().BeTrue();
        flux.QuerySelector(".dl-ver-state")!.TextContent.Trim().Should().Be("Open it alone to choose its kind");
        cut.FindAll(".dl-ver")[0].QuerySelector("input")!.HasAttribute("checked").Should().BeTrue("the SDXL checkpoint has its proposal");
    }
}
