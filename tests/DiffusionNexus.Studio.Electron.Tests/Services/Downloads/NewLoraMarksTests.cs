using Bunit;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DiffusionNexus.Studio.Electron.Tests.Support.LoraFixtures;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Downloads;

/// <summary>A LoRA whose file arrived in this session carries "New" on its card until it is opened or the viewer is left.</summary>
public sealed class NewLoraMarksTests : BunitContext
{
    private readonly FakeDownloads _downloads = new();

    private static DownloadJob Arrived(string path, DateTimeOffset at, string? message = null) =>
        FakeDownloads.Job(FakeDownloads.Request(), DownloadState.Done, finalPath: path, finishedAt: at, message: message);

    [Fact]
    public void AFreshDownload_IsMarkedNew_UntilOpened()
    {
        var card = Card(1, "Toy World");
        var marks = new NewLoraMarks(_downloads, () => new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        var raised = 0;
        marks.Changed += () => raised++;
        marks.IsNew(card).Should().BeFalse();

        _downloads.Current = new([Arrived(card.FilePath.ToUpperInvariant(), new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero))], false);
        _downloads.RaiseChanged();

        marks.IsNew(card).Should().BeTrue("the path is the card's, in any case");
        raised.Should().Be(1);

        marks.Seen(card);
        marks.IsNew(card).Should().BeFalse();

        // The same done job seen again later is not new again.
        _downloads.RaiseChanged();
        marks.IsNew(card).Should().BeFalse();
    }

    [Fact]
    public void ADownloadDoneBeforeTheMarksWereMade_IsNewToo()
    {
        // The marks are made when the LoRA Viewer is first opened; a LoRA that arrived before still came in this session.
        var card = Card(1, "Toy World");
        _downloads.Current = new([Arrived(card.FilePath, new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero))], false);

        var marks = new NewLoraMarks(_downloads, () => new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

        marks.IsNew(card).Should().BeTrue();
    }

    [Fact]
    public void AnOlderVersionDownloadedIntoAnExistingCard_MarksThatCard()
    {
        var card = Card(1, "Toy World", pageId: 2833924);
        var job = FakeDownloads.Job(FakeDownloads.Request() with { CivitaiModelId = 2833924 }, DownloadState.Done,
            finalPath: @"X:\Fixture\Loras\an_older_version.safetensors", finishedAt: new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));
        _downloads.Current = new([job], false);

        var marks = new NewLoraMarks(_downloads, () => new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

        marks.IsNew(card).Should().BeTrue("the download belongs to the card's Civitai page");
        marks.IsNew(Card(2, "Other page", pageId: 1)).Should().BeFalse();
        marks.Seen(card);
        marks.IsNew(card).Should().BeFalse();
    }

    private static DiffusionNexus.Studio.Core.Library.LoraCard InFolder(DiffusionNexus.Studio.Core.Library.LoraCard c, string folder) => new()
    {
        Key = c.Key + folder, ModelIds = c.ModelIds, Name = c.Name, BaseModels = c.BaseModels, TriggerWords = c.TriggerWords,
        FileName = c.FileName, FilePath = Path.Combine(folder, c.FileName + ".safetensors"), FolderPath = folder,
        CivitaiPageId = c.CivitaiPageId, Verdict = c.Verdict,
    };

    private DownloadJob PageDownload(string path) =>
        FakeDownloads.Job(FakeDownloads.Request() with { CivitaiModelId = 2833924 }, DownloadState.Done,
            finalPath: path, finishedAt: new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public void ADownloadOutsideTheLoraFolders_MarksNoCard()
    {
        var card = Card(1, "Toy World", pageId: 2833924);
        _downloads.Current = new([PageDownload(@"Y:\Elsewhere\toy_v2.safetensors")], false);

        var marks = new NewLoraMarks(_downloads, () => new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

        marks.IsNew(card).Should().BeFalse("the file is not where the card is");
    }

    [Fact]
    public void ADownloadIntoAnotherLoraFolder_MarksOnlyThatFoldersCard()
    {
        var inA = InFolder(Card(1, "Toy World", pageId: 2833924), @"X:\Fixture\A");
        var inB = InFolder(Card(1, "Toy World", pageId: 2833924), @"X:\Fixture\B");
        _downloads.Current = new([PageDownload(@"X:\Fixture\B\Krea 2\toy_v2.safetensors")], false);

        var marks = new NewLoraMarks(_downloads, () => new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

        marks.IsNew(inB).Should().BeTrue();
        marks.IsNew(inA).Should().BeFalse();
    }

    [Fact]
    public void LeavingTheViewer_ForgetsTheMarks()
    {
        var card = Card(1, "Toy World");
        var marks = new NewLoraMarks(_downloads, () => DateTimeOffset.MinValue);
        _downloads.Current = new([Arrived(card.FilePath, DateTimeOffset.UtcNow)], false);
        _downloads.RaiseChanged();

        marks.ForgetAll();

        marks.IsNew(card).Should().BeFalse();
    }

    [Fact]
    public void ADownloadFromAnEarlierSession_OrNotInTheLibrary_IsNotNew()
    {
        var card = Card(1, "Toy World");
        var marks = new NewLoraMarks(_downloads, () => new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

        _downloads.Current = new(
        [
            Arrived(card.FilePath, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero)),
            Arrived(Card(2, "Not added").FilePath, DateTimeOffset.MaxValue, "The file is saved, but Studio could not add it to the library: x."),
        ], false);
        _downloads.RaiseChanged();

        marks.IsNew(card).Should().BeFalse();
        marks.IsNew(Card(2, "Not added")).Should().BeFalse();
    }

    [Fact]
    public void TheTile_ShowsNew_AndRendersAgainOnlyWhenTheMarkChanges()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IClipboard>(new NullClipboard());
        Services.AddSingleton<IDesktopShell>(new FakeDesktopShell());
        var card = Card(1, "Toy World");
        var cut = Render<LoraTile>(p => p.Add(t => t.Card, card).Add(t => t.IsNew, true));
        cut.Find(".lv-tile-chip.new").TextContent.Should().Be("New");
        var renders = cut.RenderCount;

        cut.Render(p => p.Add(t => t.Card, card).Add(t => t.IsNew, true));
        cut.RenderCount.Should().Be(renders, "nothing it shows changed");

        cut.Render(p => p.Add(t => t.Card, card).Add(t => t.IsNew, false));
        cut.RenderCount.Should().Be(renders + 1);
        cut.FindAll(".lv-tile-chip.new").Should().BeEmpty();
    }
}
