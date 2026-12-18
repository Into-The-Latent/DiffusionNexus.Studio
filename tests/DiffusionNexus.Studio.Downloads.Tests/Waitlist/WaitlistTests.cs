using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Downloads.Waitlist;
using FluentAssertions;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Waitlist.WaitlistFixture;

namespace DiffusionNexus.Studio.Downloads.Tests.Waitlist;

/// <summary>
/// The waitlist service: adding, removing, its file across restarts, the old app's list once, a file that cannot be read,
/// a save that fails, and the clock. The old app's <c>CivitaiWaitlistTests</c> under the new types. Nothing here calls
/// Civitai: adding takes what the offer holds.
/// </summary>
public sealed class WaitlistTests : IDisposable
{
    private readonly WaitlistFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task Add_CapturesTheDateAndTheFile()
    {
        var list = await _f.StartedAsync();
        var version = Version(3224172, Now.AddDays(7), sha: "AABB", fileName: "ea.safetensors");

        (await _f.AddAsync(list, Model(77, "Test LoRA", version), 3224172)).Should().Be(WaitlistAdd.Added);

        var e = list.Current.Entries.Single();
        (e.ModelId, e.VersionId, e.ModelName, e.VersionName, e.BaseModel, e.Category).Should().Be((77, 3224172, "Test LoRA", "v3224172", "Krea 2", "Style"));
        (e.FileName, e.SizeBytes, e.Sha256).Should().Be(("ea.safetensors", 1024 * 1024, "AABB"));
        e.FreeAt.Should().Be(Now.AddDays(7));
        e.AddedAt.Should().Be(Now);
        e.State.Should().Be(WaitState.Waiting);
        e.PictureUrl.Should().Contain("3224172", "a safe page's picture is its safe one");
        e.IsNsfw.Should().BeFalse();
        _f.Civitai.Invocations.Should().BeEmpty("adding asks Civitai nothing");
    }

    [Fact]
    public async Task Add_AnNsfwPage_KeepsItsNsfwPicture_AndIsNsfw()
    {
        var list = await _f.StartedAsync();

        await _f.AddAsync(list, Model(77, "Test LoRA", Version(1, Now.AddDays(7))), 1, nsfw: true);

        list.Current.Entries.Single().IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task Add_TheSameVersionTwice_IsAlreadyThere()
    {
        var list = await _f.StartedAsync();

        (await _f.AddEarlyAccessAsync(list, 10)).Should().Be(WaitlistAdd.Added);
        (await _f.AddEarlyAccessAsync(list, 10)).Should().Be(WaitlistAdd.AlreadyThere);

        list.Current.Entries.Should().HaveCount(1);
    }

    [Fact]
    public async Task Add_AVersionForSaleForGood_IsRefused()
    {
        var list = await _f.StartedAsync();

        (await _f.AddAsync(list, Model(77, "Test LoRA", Version(11, deadline: null, permanent: true)), 11))
            .Should().Be(WaitlistAdd.Paid, "a version for sale for good never becomes free");

        list.Current.Entries.Should().BeEmpty();
        File.Exists(_f.File).Should().BeTrue("the start wrote that the old list was read");
    }

    [Fact]
    public async Task Add_AVersionNotInEarlyAccess_IsRefused()
    {
        var list = await _f.StartedAsync();

        (await _f.AddAsync(list, Model(77, "Test LoRA", Free(12)), 12)).Should().Be(WaitlistAdd.NotEarlyAccess);

        list.Current.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task Add_RaisesChanged_AfterTheListIsSaved()
    {
        var list = await _f.StartedAsync();
        var savedWhenRaised = false;
        list.Changed += () => savedWhenRaised = File.ReadAllText(_f.File).Contains("\"versionId\": 13");

        await _f.AddEarlyAccessAsync(list, 13);

        savedWhenRaised.Should().BeTrue();
    }

    [Fact]
    public async Task Remove_Saves()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 50);

        await list.RemoveAsync(50);

        list.Current.Entries.Should().BeEmpty();
        (await _f.StartedAsync()).Current.Entries.Should().BeEmpty("the removal was saved");
    }

    [Fact]
    public async Task Restart_Restores()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 42, days: 3, sha: "CCDD");

        var restored = await _f.StartedAsync();

        restored.Current.Entries.Should().Equal(list.Current.Entries);
        restored.Current.Entries.Single().FreeAt.Should().Be(Now.AddDays(3));
    }

    [Fact]
    public async Task ADateThatPassedWhileClosed_IsFreeAtStart()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 43, days: 2);
        list.Dispose();

        _f.Clock.Advance(TimeSpan.FromDays(3));
        var restored = await _f.StartedAsync();

        restored.Current.Entries.Single().IsFree.Should().BeTrue();
        restored.Current.FreeCount.Should().Be(1);
        _f.Civitai.Invocations.Should().BeEmpty("the start asks Civitai nothing");
    }

    [Fact]
    public async Task Current_PutsTheFreeOnesFirst_ThenByDate_NoDateLast_ThenByWhenAdded()
    {
        var list = await _f.StartedAsync();
        await _f.AddAsync(list, Model(77, "No date", Version(1, deadline: null, permanent: false)), 1);
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        await _f.AddEarlyAccessAsync(list, 2, days: 5);
        await _f.AddEarlyAccessAsync(list, 3, days: 2);
        await _f.AddEarlyAccessAsync(list, 4, days: 1.5);
        _f.Clock.Advance(TimeSpan.FromDays(1.6));

        list.Current.Entries.Select(e => e.VersionId).Should().Equal(4, 3, 2, 1);
        list.Current.Entries[0].IsFree.Should().BeTrue();
        list.Current.Has(3).Should().BeTrue();
        list.Current.Has(9).Should().BeFalse();
    }

    // ---- The old app's list ----

    private void WriteOldList(params int[] versionIds)
    {
        var entries = new JsonArray();
        foreach (var id in versionIds)
        {
            entries.Add(new JsonObject
            {
                ["ModelId"] = 7,
                ["VersionId"] = id,
                ["ModelName"] = $"Old {id}",
                ["VersionName"] = "v1",
                ["BaseModel"] = "Krea 2",
                ["Category"] = "Style",
                ["FileName"] = $"old{id}.safetensors",
                ["DownloadUrl"] = $"https://civitai.com/api/download/models/{id}",
                ["SizeBytes"] = 1024,
                ["AddedAt"] = "2026-08-13T10:00:00+00:00",
                ["EarlyAccessDeadline"] = Now.AddDays(30).ToString("O"),
                ["Status"] = "Waiting",
            });
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_f.OldFile)!);
        File.WriteAllText(_f.OldFile, entries.ToJsonString());
    }

    [Fact]
    public async Task TheOldList_ComesOverOnce()
    {
        WriteOldList(101, 102);
        var before = File.ReadAllBytes(_f.OldFile);

        var list = await _f.StartedAsync();

        list.Current.Entries.Select(e => e.VersionId).Should().BeEquivalentTo([101, 102]);
        JsonNode.Parse(File.ReadAllText(_f.File))!["oldAppRead"]!.GetValue<bool>().Should().BeTrue();
        File.ReadAllBytes(_f.OldFile).Should().Equal(before, "the old app's list is only read");

        // Read once: what the old app adds later does not come over.
        WriteOldList(101, 102, 103);
        (await _f.StartedAsync()).Current.Entries.Should().HaveCount(2);
    }

    [Fact]
    public async Task TheOldList_IsMarkedRead_AlsoWhenThereIsNone()
    {
        await _f.StartedAsync();

        JsonNode.Parse(File.ReadAllText(_f.File))!["oldAppRead"]!.GetValue<bool>().Should().BeTrue();
        WriteOldList(101);
        (await _f.StartedAsync()).Current.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task ARemovedImportedEntry_StaysRemoved()
    {
        WriteOldList(101, 102);
        var list = await _f.StartedAsync();

        await list.RemoveAsync(101);

        (await _f.StartedAsync()).Current.Entries.Select(e => e.VersionId).Should().Equal(102);
    }

    [Fact]
    public async Task TheOldList_LeavesOutWhatTheListHas()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 101);
        list.Dispose();
        // A file from before the old list was read: it holds the version already.
        var root = JsonNode.Parse(File.ReadAllText(_f.File))!;
        root["oldAppRead"] = false;
        File.WriteAllText(_f.File, root.ToJsonString());
        WriteOldList(101, 102);

        var restored = await _f.StartedAsync();

        restored.Current.Entries.Select(e => e.VersionId).Should().BeEquivalentTo([101, 102]);
        restored.Current.Entries.Single(e => e.VersionId == 101).ModelName.Should().Be("Test LoRA", "the list's own entry stays");
    }

    // ---- A file that cannot be read, a save that fails ----

    [Fact]
    public async Task AnUnreadableFile_IsNotOverwrittenAtStart()
    {
        File.WriteAllText(_f.File, "{ cut off by a kill");
        WriteOldList(101);

        var list = await _f.StartedAsync();

        list.Current.Entries.Should().BeEmpty();
        list.Current.Problem.Should().Be("The waitlist could not be read. Its file is kept.");
        File.ReadAllText(_f.File).Should().Be("{ cut off by a kill", "nothing is written until the list changes");
        Directory.GetFiles(Path.GetDirectoryName(_f.File)!).Should().HaveCount(1);
    }

    [Fact]
    public async Task AnUnreadableFile_IsKeptAside_AtTheFirstChange()
    {
        File.WriteAllText(_f.File, "{ cut off by a kill");
        var list = await _f.StartedAsync();

        await _f.AddEarlyAccessAsync(list, 7);

        File.ReadAllText(_f.File + ".unreadable").Should().Be("{ cut off by a kill");
        (await WaitlistFile.ReadAsync(_f.File, CancellationToken.None))!.Entries.Select(e => e.VersionId).Should().Equal(7);
        list.Current.Problem.Should().Be("The waitlist could not be read and was set aside.");
    }

    [Fact]
    public async Task AnUnreadableFile_ThatCannotBeKeptAside_IsNeverWrittenOver()
    {
        File.WriteAllText(_f.File, "{ cut off by a kill");
        File.WriteAllText(_f.File + ".unreadable", "an older one");
        var list = await _f.StartedAsync();

        // Another program holds the file without letting it be moved.
        using (new FileStream(_f.File, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await _f.AddEarlyAccessAsync(list, 7);

            list.Current.Entries.Should().ContainSingle("the change stays in memory");
            list.Current.Problem.Should().StartWith("The waitlist could not be saved: ");
        }

        File.ReadAllText(_f.File).Should().Be("{ cut off by a kill");
        File.ReadAllText(_f.File + ".unreadable").Should().Be("an older one", "an earlier one is never overwritten");

        // The next change tries again, and keeps the unreadable one under the next free name.
        await list.RemoveAsync(7);
        File.ReadAllText(_f.File + ".unreadable.2").Should().Be("{ cut off by a kill");
    }

    [Fact]
    public async Task AFailedSave_KeepsTheChange_AndSaysSo_AndIsTriedAgain()
    {
        var list = await _f.StartedAsync();
        _f.BeforeSave = _ => throw new IOException("The disk is full.");

        await _f.AddEarlyAccessAsync(list, 8);

        list.Current.Entries.Should().ContainSingle();
        list.Current.Problem.Should().Be("The waitlist could not be saved: The disk is full.");

        _f.BeforeSave = null;
        await _f.AddEarlyAccessAsync(list, 9);

        list.Current.Problem.Should().BeNull();
        (await WaitlistFile.ReadAsync(_f.File, CancellationToken.None))!.Entries.Select(e => e.VersionId).Should().BeEquivalentTo([8, 9]);
    }

    // ---- The clock ----

    [Fact]
    public async Task TheClock_RaisesChanged_WhenADatePasses_AndAsksNobody()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 20, days: 1.5);
        var written = File.GetLastWriteTimeUtc(_f.File);
        var text = File.ReadAllText(_f.File);
        var raised = 0;
        list.Changed += () => raised++;

        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        raised.Should().Be(0, "nothing changed state");

        _f.Clock.Advance(TimeSpan.FromDays(1.5));
        raised.Should().Be(1);
        list.Current.FreeCount.Should().Be(1);

        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        raised.Should().Be(1, "it was free already");

        _f.Civitai.Invocations.Should().BeEmpty();
        _f.Downloads.Verify(d => d.AddAsync(It.IsAny<IReadOnlyList<DownloadRequest>>(), It.IsAny<CancellationToken>()), Times.Never);
        File.ReadAllText(_f.File).Should().Be(text, "the clock saves nothing");
        File.GetLastWriteTimeUtc(_f.File).Should().Be(written);
    }

    [Fact]
    public async Task TheStart_AsksNobody_AndDownloadsNothing()
    {
        WriteOldList(101);
        _f.Clock.Advance(TimeSpan.FromDays(60));

        var list = await _f.StartedAsync();

        list.Current.FreeCount.Should().Be(1);
        _f.Civitai.Invocations.Should().BeEmpty();
        _f.Cache.Invocations.Should().BeEmpty();
        _f.Downloads.Invocations.Should().BeEmpty();
    }

    [Fact]
    public void OldAppFile_IsBesideTheOldAppsDataFolder()
    {
        CivitaiWaitlist.OldAppFileBeside(@"C:\Users\x\AppData\Local\DiffusionNexus\Data\Diffusion_Nexus-core.db")
            .Should().Be(@"C:\Users\x\AppData\Local\DiffusionNexus\civitai-waitlist.json");
        CivitaiWaitlist.OldAppFileBeside(@"E:\Temp\scratch\old\Data\old.db").Should().Be(@"E:\Temp\scratch\old\civitai-waitlist.json");
        CivitaiWaitlist.OldAppFileBeside(@"C:\old.db").Should().BeNull("a database at a drive's root has no old app folder");
        CivitaiWaitlist.OldAppFileBeside("").Should().BeNull();
    }
}
