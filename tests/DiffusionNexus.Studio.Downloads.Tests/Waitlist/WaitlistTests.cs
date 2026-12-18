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

    // ---- Where the old app's list is (review round 1, finding D) ----

    private const string LocalAppData = @"C:\Users\x\AppData\Local";

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\DiffusionNexus\Data\Diffusion_Nexus-core.db", false)]
    [InlineData(@"E:\Temp\scratch\old\DATA\old.db", true)]
    public void OldAppFile_BesideADataFolder_IsTheFolderAboveIt(string database, bool ownDataFolder)
    {
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(database))!;

        CivitaiWaitlist.OldAppFile(database, ownDataFolder, LocalAppData).Should().Be(Path.Combine(folder, "civitai-waitlist.json"));
    }

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\DiffusionNexus\Data\Diffusion_Nexus-core.db")]
    [InlineData(@"c:\users\X\appdata\local\diffusionnexus\data\Diffusion_Nexus-core.db")]
    [InlineData(@"C:\Users\x\AppData\Local\DiffusionNexus\.\Data\Diffusion_Nexus-core.db")]
    public void OldAppFile_TheDefaultDatabase_InARunWithItsOwnDataFolder_IsNone(string database)
    {
        // Review round 1, second change: a run with its own data folder (a test run) never reads the old list from the old
        // app's usual place, whatever its settings say: case and spelling of the path do not matter.
        CivitaiWaitlist.OldAppFile(database, ownDataFolder: true, LocalAppData).Should().BeNull();
        CivitaiWaitlist.OldAppFile(database, ownDataFolder: true, LocalAppData + "\\").Should().BeNull("a trailing separator does not matter");
    }

    [Fact]
    public void OldAppFile_AScratchDataFolderDatabase_InARunWithItsOwnDataFolder_IsTheFolderAboveIt()
    {
        CivitaiWaitlist.OldAppFile(@"E:\Temp\studio47\oldapp\Data\Diffusion_Nexus-core.db", ownDataFolder: true, LocalAppData)
            .Should().Be(@"E:\Temp\studio47\oldapp\civitai-waitlist.json");
    }

    [Fact]
    public void OldAppFile_ForADatabaseElsewhere_IsTheOldAppsOwnPlace()
    {
        // The old app writes its list to %LOCALAPPDATA%\DiffusionNexus whatever its database's place (a portable one).
        CivitaiWaitlist.OldAppFile(@"D:\Apps\DiffusionNexus\Diffusion_Nexus-core.db", ownDataFolder: false, LocalAppData)
            .Should().Be(@"C:\Users\x\AppData\Local\DiffusionNexus\civitai-waitlist.json");
        CivitaiWaitlist.OldAppFile("", ownDataFolder: false, LocalAppData)
            .Should().Be(@"C:\Users\x\AppData\Local\DiffusionNexus\civitai-waitlist.json");
    }

    [Fact]
    public void OldAppFile_ForADatabaseElsewhere_InARunWithItsOwnDataFolder_IsNone()
    {
        // A test run never reads the owner's list from its usual place.
        CivitaiWaitlist.OldAppFile(@"D:\Apps\DiffusionNexus\Diffusion_Nexus-core.db", ownDataFolder: true, LocalAppData).Should().BeNull();
        CivitaiWaitlist.OldAppFile(@"C:\old.db", ownDataFolder: true, LocalAppData).Should().BeNull();
    }

    // ---- Review round 1 ----

    private void WriteOld(params (int Id, bool Nsfw, string? Picture)[] entries)
    {
        var array = new JsonArray();
        foreach (var (id, nsfw, picture) in entries)
        {
            array.Add(new JsonObject
            {
                ["ModelId"] = 7,
                ["VersionId"] = id,
                ["ModelName"] = $"Old {id}",
                ["VersionName"] = "v1",
                ["FileName"] = $"old{id}.safetensors",
                ["SizeBytes"] = 1024,
                ["PreviewImageUrl"] = picture,
                ["IsNsfw"] = nsfw,
                ["AddedAt"] = "2026-08-13T10:00:00+00:00",
                ["EarlyAccessDeadline"] = Now.AddDays(30).ToString("O"),
                ["Status"] = "Waiting",
            });
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_f.OldFile)!);
        File.WriteAllText(_f.OldFile, array.ToJsonString());
    }

    [Fact]
    public async Task AnUnreadableFile_WhoseFirstWriteFails_StaysInPlace_AndTheOldListStaysRead()
    {
        // Review round 1, finding A: the unreadable file was moved aside before the write; when that write failed and Studio
        // closed, no file was left, and the next start brought back what the user had removed from the old list.
        WriteOld((101, false, null), (102, false, null));
        var first = await _f.StartedAsync();
        await first.RemoveAsync(101);
        first.Dispose();

        File.WriteAllText(_f.File, "{ damaged");
        var second = await _f.StartedAsync();
        Directory.CreateDirectory(_f.File + ".tmp");
        await _f.AddEarlyAccessAsync(second, 7);
        second.Current.Problem.Should().StartWith("The waitlist could not be saved");
        File.ReadAllText(_f.File).Should().Be("{ damaged", "a failed write leaves the original where it is");
        File.ReadAllText(_f.File + ".unreadable").Should().Be("{ damaged", "a copy is kept beside it");
        second.Dispose();
        Directory.Delete(_f.File + ".tmp");

        var third = await _f.StartedAsync();

        third.Current.Entries.Should().BeEmpty("nothing of the old list comes back");
        File.ReadAllText(_f.File).Should().Be("{ damaged");
    }

    [Fact]
    public async Task AnUnreadableFile_IsCopiedAsideOnce_AndReplacedByTheNextWrite()
    {
        File.WriteAllText(_f.File, "{ damaged");
        var list = await _f.StartedAsync();
        _f.BeforeSave = _ => throw new IOException("The disk is full.");
        await _f.AddEarlyAccessAsync(list, 7);
        _f.BeforeSave = null;

        await _f.AddEarlyAccessAsync(list, 8);

        File.ReadAllText(_f.File + ".unreadable").Should().Be("{ damaged");
        File.Exists(_f.File + ".unreadable.2").Should().BeFalse("one copy is enough");
        (await WaitlistFile.ReadAsync(_f.File, CancellationToken.None))!.Entries.Select(e => e.VersionId).Should().BeEquivalentTo([7, 8]);
    }

    [Fact]
    public async Task AnOldEntry_NotNsfw_HasNoPicture()
    {
        // Review round 1, finding C: the old app's picture of an entry it calls safe may be an NSFW one.
        WriteOld((101, false, "https://image.civitai.com/x/first-image-of-the-version.jpeg"), (102, true, "https://image.civitai.com/x/nsfw.jpeg"));

        var list = await _f.StartedAsync();

        list.Current.Entries.Single(e => e.VersionId == 101).PictureUrl.Should().BeNull();
        list.Current.Entries.Single(e => e.VersionId == 102).PictureUrl.Should().Be("https://image.civitai.com/x/nsfw.jpeg");
    }

    [Fact]
    public async Task TheClock_RaisesChanged_WhenTheTimeLeftChanges()
    {
        // Review round 1, finding E: "Free in 3 days" must become "Free in 2 days" on screen while the panel stays open.
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 7, days: 3);
        var raised = 0;
        list.Changed += () => raised++;
        var before = WaitText.Row(list.Current.Entries.Single(), _f.Clock.GetUtcNow());

        for (var i = 0; i < 60 * 47; i++)
            _f.Clock.Advance(TimeSpan.FromMinutes(1));

        var after = WaitText.Row(list.Current.Entries.Single(), _f.Clock.GetUtcNow());
        (before, after).Should().Be(("Free in 3 days", "Free in 2 days"));
        raised.Should().Be(1, "once, when the text moved from 3 days to 2 days; never for a tick that changed nothing shown");
    }

    [Fact]
    public async Task TheClock_RaisesChanged_ForEveryMinute_InTheLastHour()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 7, days: 1.5);
        _f.Clock.Advance(TimeSpan.FromDays(1.5) - TimeSpan.FromMinutes(3));
        var raised = 0;
        list.Changed += () => raised++;

        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        _f.Clock.Advance(TimeSpan.FromMinutes(1));

        raised.Should().Be(2, "\"3 minutes\" became \"2 minutes\", then \"1 minute\"");
        _f.Civitai.Invocations.Should().BeEmpty();
    }
}
