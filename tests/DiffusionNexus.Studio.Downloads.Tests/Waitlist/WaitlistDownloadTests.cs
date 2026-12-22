using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using DiffusionNexus.Studio.Downloads.Waitlist;
using FluentAssertions;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Waitlist.WaitlistFixture;

namespace DiffusionNexus.Studio.Downloads.Tests.Waitlist;

/// <summary>
/// "Download" on the list: the old app's <c>CivitaiWaitlistMoveToQueueTests</c> under the new types. Civitai is asked first;
/// only a version it confirms free is requested from the offers and added to the queue, and then it leaves the list.
/// </summary>
public sealed class WaitlistDownloadTests : IDisposable
{
    private readonly WaitlistFixture _f = new();

    public void Dispose() => _f.Dispose();

    /// <summary>An entry for version 600 of model 77 ("Test LoRA"), whose date the test clock has passed.</summary>
    private async Task<CivitaiWaitlist> FreeByTheClockAsync(int versionId = 600, string? sha = null)
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, versionId, days: 2, sha: sha);
        _f.Clock.Advance(TimeSpan.FromDays(3));
        list.Current.Entries.Single(e => e.VersionId == versionId).IsFree.Should().BeTrue();
        return list;
    }

    private void FreeOnCivitai(int versionId = 600)
    {
        _f.VersionIs(versionId, Free(versionId));
        _f.ModelIs(Model(77, "Test LoRA", Free(versionId)));
    }

    private void NothingQueued() =>
        _f.Downloads.Verify(d => d.AddAsync(It.IsAny<IReadOnlyList<DownloadRequest>>(), It.IsAny<CancellationToken>()), Times.Never);

    [Fact]
    public async Task Free_IsQueued_AndLeavesTheList()
    {
        var list = await FreeByTheClockAsync();
        FreeOnCivitai();

        var result = await list.DownloadAsync(600);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.Queued, "Test LoRA v600 is downloading.", 600));
        var request = _f.Added.Single().Single();
        (request.Key, request.FileName, request.AskedBy, request.Kind).Should().Be(("civitai:file:6000", "f600.safetensors", "Waitlist", DownloadKind.Lora));
        request.TargetDirectory.Should().Be(Root + @"\Krea 2\Style", "the settings' folder, sorted as set: both ticks are on");
        list.Current.Entries.Should().BeEmpty();
        (await _f.StartedAsync()).Current.Entries.Should().BeEmpty("the removal was saved");
        _f.Cache.Verify(c => c.InvalidateVersion(600), Times.Once);
    }

    [Fact]
    public async Task StillEarlyAccess_Stays_WithTheNewDate()
    {
        var list = await FreeByTheClockAsync();
        // The creator moved the date: ten more days from now.
        _f.VersionIs(600, Version(600, Now.AddDays(13)));

        var result = await list.DownloadAsync(600);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.StillEarlyAccess, "It is still in early access: free in 10 days.", 600));
        NothingQueued();
        var entry = list.Current.Entries.Single();
        (entry.State, entry.FreeAt).Should().Be((WaitState.Waiting, Now.AddDays(13)));
        (await _f.StartedAsync()).Current.Entries.Single().FreeAt.Should().Be(Now.AddDays(13), "the new date was saved");
    }

    [Fact]
    public async Task StillEarlyAccess_WithoutADate_SaysSo()
    {
        var list = await FreeByTheClockAsync();
        _f.VersionIs(600, Version(600, deadline: null, permanent: false));

        (await list.DownloadAsync(600)).Should().Be(
            new WaitlistDownload(WaitlistDownloadResult.StillEarlyAccess, "It is still in early access: no end date named.", 600));
    }

    [Fact]
    public async Task ForSaleForGoodNow_Stays()
    {
        var list = await FreeByTheClockAsync();
        _f.VersionIs(600, Version(600, deadline: null, permanent: true));

        (await list.DownloadAsync(600)).Should().Be(
            new WaitlistDownload(WaitlistDownloadResult.Paid, "It is for sale for good now and will not become free.", 600));
        NothingQueued();
        list.Current.Entries.Single().State.Should().Be(WaitState.Paid);
    }

    [Fact]
    public async Task Gone_Stays_WithItsNote()
    {
        var list = await FreeByTheClockAsync();
        _f.VersionIs(600, null);

        (await list.DownloadAsync(600)).Should().Be(new WaitlistDownload(WaitlistDownloadResult.Gone, "This version is no longer on Civitai.", 600));
        NothingQueued();
    }

    [Fact]
    public async Task Republished_QueuesTheNewVersion()
    {
        // Issue #617 of the old app: version 602 was deleted, the same file lives on as version 700 of model 88.
        const string sha = "AABBCC";
        var list = await FreeByTheClockAsync(602, sha);
        _f.VersionIs(602, null);
        var moved = Free(700, sha: sha, modelId: 88);
        _f.HashFinds(sha, moved);
        _f.ModelIs(Model(88, "Moved LoRA", moved));

        var result = await list.DownloadAsync(602);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.Queued, "Test LoRA v602 is downloading.", 700));
        var request = _f.Added.Single().Single();
        (request.Key, request.CivitaiModelId).Should().Be(("civitai:file:7000", 88));
        list.Current.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task RepublishedAsNonPrimaryFile_QueuesThatFile()
    {
        // Review #624 of the old app: the new version has a new primary file next to ours; the download must be the file
        // the entry followed by its hash, not whatever is primary now.
        const string sha = "AABBCC";
        var list = await FreeByTheClockAsync(603, sha);
        _f.VersionIs(603, null);
        var moved = Free(701, modelId: 88) with
        {
            Files =
            [
                new CivitaiModelFile { Id = 1, Name = "new-fp8.safetensors", Primary = true, SizeKB = 10, DownloadUrl = "https://civitai.example/fp8", Hashes = new CivitaiFileHashes { SHA256 = "FF00" } },
                new CivitaiModelFile { Id = 2, Name = "ours-renamed.safetensors", Primary = false, SizeKB = 20, DownloadUrl = "https://civitai.example/ours", Hashes = new CivitaiFileHashes { SHA256 = sha.ToLowerInvariant() } },
            ],
        };
        _f.HashFinds(sha, moved);
        _f.ModelIs(Model(88, "Moved LoRA", moved));

        await list.DownloadAsync(603);

        var request = _f.Added.Single().Single();
        (request.FileName, request.Url, request.Sha256, request.Key).Should().Be(
            ("ours-renamed.safetensors", "https://civitai.example/ours", sha.ToLowerInvariant(), "civitai:file:2"));
        request.SizeBytes.Should().Be(20 * 1024);
        request.Payload.Should().Contain("ours-renamed.safetensors", "the library learns the file that arrives");
    }

    [Fact]
    public async Task AlreadyInTheLibrary_LeavesTheList_WithoutAJob()
    {
        var list = await FreeByTheClockAsync();
        FreeOnCivitai();
        _f.Installed = new InstalledLoras(new HashSet<int> { 600 }, new HashSet<string>(StringComparer.Ordinal));

        var result = await list.DownloadAsync(600);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.AlreadyInLibrary, "Test LoRA v600 is already in your library.", 600));
        NothingQueued();
        list.Current.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task ApiFails_Stays_NothingQueued()
    {
        var list = await FreeByTheClockAsync();
        _f.Civitai.Setup(c => c.GetModelVersionAsync(600, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("network down"));

        var result = await list.DownloadAsync(600);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.CouldNotCheck, "Civitai could not be reached. Nothing was downloaded.", 600));
        NothingQueued();
        var entry = list.Current.Entries.Single();
        entry.FreeAt.Should().Be(Now.AddDays(2), "a failed check keeps the old date");
        entry.IsFree.Should().BeTrue("its date has passed: the next click checks again");
    }

    [Fact]
    public async Task TheModelCannotBeRead_Stays_NothingQueued()
    {
        var list = await FreeByTheClockAsync();
        _f.VersionIs(600, Free(600));
        _f.Civitai.Setup(c => c.GetModelAsync(77, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("reset"));

        var result = await list.DownloadAsync(600);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.CouldNotCheck, "The download could not be added: Civitai could not be reached.", 600));
        NothingQueued();
        list.Current.Entries.Should().ContainSingle();
    }

    [Fact]
    public async Task NoLoraFolder_Stays()
    {
        var list = await FreeByTheClockAsync();
        FreeOnCivitai();
        _f.Settings = new StudioSettings(UpdateChannel.Stable);

        var result = await list.DownloadAsync(600);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.NoLoraFolder, "No LoRA folder is set. Add one in Settings.", 600));
        NothingQueued();
        list.Current.Entries.Should().ContainSingle();
    }

    [Fact]
    public async Task TwoCallsAtOnce_MakeOneJob()
    {
        var list = await FreeByTheClockAsync();
        FreeOnCivitai();
        var answer = new TaskCompletionSource<CivitaiModelVersion?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _f.Civitai.Setup(c => c.GetModelVersionAsync(600, It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(answer.Task);
        var removals = 0;
        list.Changed += () => { if (list.Current.Entries.Count == 0) removals++; };

        // Two windows, or a double click.
        var first = list.DownloadAsync(600);
        var second = list.DownloadAsync(600);
        answer.SetResult(Free(600));
        var results = await Task.WhenAll(first, second);

        results.Should().AllBeEquivalentTo(new WaitlistDownload(WaitlistDownloadResult.Queued, "Test LoRA v600 is downloading.", 600));
        _f.Added.Should().ContainSingle();
        _f.Civitai.Verify(c => c.GetModelVersionAsync(600, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
        removals.Should().Be(1, "the entry is removed once");
    }

    [Fact]
    public async Task ADownload_ThatFollows_GuardsTheNewIdToo()
    {
        // Review round 1, finding F: the call follows the file to version 701 while it runs; a click on the new row joins it.
        const string sha = "AABBCC";
        var list = await FreeByTheClockAsync(603, sha);
        _f.VersionIs(603, null);
        var moved = Free(701, sha: sha.ToLowerInvariant(), modelId: 88);
        _f.HashFinds(sha, moved);
        _f.VersionIs(701, moved);
        var model = new TaskCompletionSource<CivitaiModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var modelCalls = 0;
        _f.Civitai.Setup(c => c.GetModelAsync(88, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(() => { Interlocked.Increment(ref modelCalls); return model.Task; });

        var first = list.DownloadAsync(603);
        await Wait.Until(() => Volatile.Read(ref modelCalls) == 1, "the first call to reach the offers");
        list.Current.Entries.Should().ContainSingle(e => e.VersionId == 701, "the follow is applied");
        var second = list.DownloadAsync(701);
        await Task.Delay(100);
        model.SetResult(Model(88, "Moved", moved));
        var results = await Task.WhenAll(first, second);

        Volatile.Read(ref modelCalls).Should().Be(1, "the second call joined the first");
        _f.Added.Should().ContainSingle();
        results[1].Should().Be(results[0]);
        results[0].Should().Be(new WaitlistDownload(WaitlistDownloadResult.Queued, "Test LoRA v603 is downloading.", 701));
    }

    [Fact]
    public async Task ADownload_ThatFollows_AndIsStillEarlyAccess_NamesTheNewVersion()
    {
        const string sha = "AABBCC";
        var list = await FreeByTheClockAsync(603, sha);
        _f.VersionIs(603, null);
        _f.HashFinds(sha, Version(701, Now.AddDays(13), sha: sha, modelId: 88));

        var result = await list.DownloadAsync(603);

        result.Should().Be(new WaitlistDownload(WaitlistDownloadResult.StillEarlyAccess, "It is still in early access: free in 10 days.", 701));
        list.Current.Entries.Single().VersionId.Should().Be(701);
    }

    [Fact]
    public async Task NotYetFreeEntries_AreNotTouched_ByDownloadAll()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 601, days: 2);
        await _f.AddEarlyAccessAsync(list, 602, days: 30);
        _f.Clock.Advance(TimeSpan.FromDays(3));
        FreeOnCivitai(601);

        var results = await list.DownloadAllFreeAsync();

        results.Should().ContainSingle().Which.Result.Should().Be(WaitlistDownloadResult.Queued);
        _f.Civitai.Verify(c => c.GetModelVersionAsync(602, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "an entry still counting down is not asked about");
        list.Current.Entries.Single().VersionId.Should().Be(602);
    }

    [Fact]
    public async Task DownloadAll_GivesOneResultEach()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 601, days: 2);
        await _f.AddEarlyAccessAsync(list, 602, days: 2.5);
        _f.Clock.Advance(TimeSpan.FromDays(3));
        _f.VersionIs(601, Free(601));
        _f.VersionIs(602, Version(602, Now.AddDays(10)));
        _f.ModelIs(Model(77, "Test LoRA", Free(601), Version(602, Now.AddDays(10))));

        var results = await list.DownloadAllFreeAsync();

        results.Select(r => r.Result).Should().Equal(WaitlistDownloadResult.Queued, WaitlistDownloadResult.StillEarlyAccess);
        list.Current.Entries.Single().VersionId.Should().Be(602);
    }

    [Fact]
    public async Task AnNsfwEntrysDownload_IsAnNsfwJob_AlsoWhenCivitaiRatesTheModelSafeNow()
    {
        // Review round 3 of #65: the entry is NSFW for good (its flag is only ever raised), so the Waitlist tab masks
        // it in SFW mode. Its job must be masked too: the request took the fresh model's rating, and the queue showed
        // the full name the row had just hidden.
        var list = await _f.StartedAsync();
        await _f.AddAsync(list, Model(77, "Mihaila Krea", Version(600, Now.AddDays(2))), 600, nsfw: true);
        list.Current.Entries.Single().IsNsfw.Should().BeTrue();
        _f.Clock.Advance(TimeSpan.FromDays(3));
        _f.VersionIs(600, Free(600));
        _f.ModelIs(Model(77, "Mihaila Krea", Free(600)) with { Nsfw = false });

        var result = await list.DownloadAsync(600);

        result.Result.Should().Be(WaitlistDownloadResult.Queued);
        _f.Added.Single().Single().IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task ASafeEntrysDownload_KeepsTheRatingCivitaiGivesTheModelNow()
    {
        // The other way stays the offers' rule: a model Civitai rates NSFW by now is an NSFW job.
        var list = await _f.StartedAsync();
        await _f.AddAsync(list, Model(77, "Mihaila Krea", Version(600, Now.AddDays(2))), 600, nsfw: false);
        _f.Clock.Advance(TimeSpan.FromDays(3));
        _f.VersionIs(600, Free(600));
        _f.ModelIs(Model(77, "Mihaila Krea", Free(600)) with { Nsfw = true });

        var result = await list.DownloadAsync(600);

        result.Result.Should().Be(WaitlistDownloadResult.Queued);
        _f.Added.Single().Single().IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task ADownload_IsNeverStartedWithoutACall()
    {
        var list = await FreeByTheClockAsync();
        FreeOnCivitai();

        _f.Clock.Advance(TimeSpan.FromDays(10));
        await list.CheckDatesAsync();

        list.Current.FreeCount.Should().Be(1);
        NothingQueued();
    }
}
