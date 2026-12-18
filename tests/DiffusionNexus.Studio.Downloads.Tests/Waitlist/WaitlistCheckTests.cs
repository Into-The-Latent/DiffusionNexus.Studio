using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using DiffusionNexus.Studio.Downloads.Waitlist;
using FluentAssertions;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Waitlist.WaitlistFixture;

namespace DiffusionNexus.Studio.Downloads.Tests.Waitlist;

/// <summary>
/// "Check dates": the old app's <c>CivitaiWaitlistRefreshTests</c> (the outcome of a check: date moved, free, for sale for
/// good, gone, a republished file followed, a network failure), under the new types, plus how many questions go out at
/// once. Every answer comes from a fake client.
/// </summary>
public sealed class WaitlistCheckTests : IDisposable
{
    private const string Sha = "BF34D9BCCAFD2CCC92D83A6662A446FA12AAED03A98870E5902E2760ADBB110C";

    private readonly WaitlistFixture _f = new();

    public void Dispose() => _f.Dispose();

    private async Task<CivitaiWaitlist> WithEntryAsync(int versionId = 500, double days = 2)
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, versionId, days);
        return list;
    }

    private static WaitlistEntry Single(CivitaiWaitlist list) => list.Current.Entries.Single();

    // Issue #617 of the old app: the creator deleted the waitlisted version and published the same file (same SHA256) as a
    // new version of another model. The id lookup answers nothing, but the file is there.
    private async Task<CivitaiWaitlist> WithHashedEntryAsync(bool nsfw = false)
    {
        var list = await _f.StartedAsync();
        await _f.AddAsync(list, Model(866273, "Facial FLUX/KREA2", Version(3289193, Now.AddDays(2), sha: Sha, fileName: "old.safetensors", modelId: 866273)), 3289193, nsfw);
        return list;
    }

    private static CivitaiModelVersion Moved(DateTimeOffset? deadline = null, bool modelNsfw = true) =>
        Version(3271224, deadline, sha: Sha, fileName: "new.safetensors", modelId: 2893208) with
        {
            Name = "V1_Krea2",
            Model = new CivitaiVersionModelInfo { Name = "Plastic Toy World", Nsfw = modelNsfw },
        };

    [Fact]
    public async Task ExtendedDeadline_UpdatesTheDate_AndStaysWaiting()
    {
        var list = await WithEntryAsync();
        _f.VersionIs(500, Version(500, Now.AddDays(14)));

        await list.CheckDatesAsync();

        Single(list).FreeAt.Should().Be(Now.AddDays(14));
        Single(list).State.Should().Be(WaitState.Waiting);
        Single(list).LastCheckedAt.Should().Be(Now);
        _f.Cache.Verify(c => c.InvalidateVersion(500), Times.Once, "the button asks Civitai anew, never the cached answer");
    }

    [Fact]
    public async Task ConfirmedFree_IsFree()
    {
        var list = await WithEntryAsync();
        _f.VersionIs(500, Free(500));

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Free);
        Single(list).IsFree.Should().BeTrue();
        Single(list).FreeAt.Should().BeNull("Civitai's date, which a free version need not have");
    }

    [Fact]
    public async Task SwitchedToForSaleForGood_IsPaid_AndStaysListed()
    {
        var list = await WithEntryAsync();
        _f.VersionIs(500, Version(500, deadline: null, permanent: true));

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Paid);
        list.Current.Entries.Should().ContainSingle("it stays listed until the user removes it");
    }

    [Fact]
    public async Task DeletedVersion_IsGone()
    {
        var list = await WithEntryAsync();
        _f.VersionIs(500, null);

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Gone);
        Single(list).Note.Should().Be("This version is no longer on Civitai.");
        Single(list).IsFree.Should().BeFalse();
    }

    [Fact]
    public async Task VersionGone_SameFileRepublished_FollowsTheFile_AndIsFree()
    {
        var list = await WithHashedEntryAsync();
        _f.VersionIs(3289193, null);
        _f.HashFinds(Sha, Moved());
        _f.Keys.Civitai = "fixture-key";

        await list.CheckDatesAsync();

        var e = Single(list);
        e.State.Should().Be(WaitState.Free);
        (e.VersionId, e.ModelId, e.FileName).Should().Be((3271224, 2893208, "new.safetensors"));
        (e.ModelName, e.VersionName).Should().Be(("Facial FLUX/KREA2", "v3289193"), "the names shown stay");
        e.Note.Should().Be("The creator published this file again as \"Plastic Toy World — V1_Krea2\". Studio follows that one.");
        e.IsNsfw.Should().BeTrue("Open on Civitai must go by the model the entry now points at");
        _f.Civitai.Verify(c => c.GetModelVersionByHashAsync(Sha, "fixture-key", It.IsAny<CancellationToken>()), Times.Once);
        _f.Cache.Verify(c => c.InvalidateHash(Sha), Times.Once);
    }

    [Fact]
    public async Task VersionGone_SameFileRepublishedStillInEarlyAccess_WaitsForTheNewDate()
    {
        var list = await WithHashedEntryAsync();
        _f.VersionIs(3289193, null);
        _f.HashFinds(Sha, Moved(deadline: Now.AddDays(5)));

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Waiting);
        Single(list).FreeAt.Should().Be(Now.AddDays(5));
        Single(list).VersionId.Should().Be(3271224);
    }

    [Fact]
    public async Task VersionGone_FileGoneToo_IsGone()
    {
        var list = await WithHashedEntryAsync();
        _f.VersionIs(3289193, null);
        _f.HashFinds(Sha, null);

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Gone);
        Single(list).VersionId.Should().Be(3289193);
    }

    [Fact]
    public async Task VersionGone_WithoutAStoredHash_SkipsTheHashLookup()
    {
        var list = await WithEntryAsync();
        _f.VersionIs(500, null);

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Gone);
        _f.Civitai.Verify(c => c.GetModelVersionByHashAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task VersionGone_TheNewVersionIsOnTheListAlready_IsGone_WithoutASecondEntry()
    {
        var list = await WithHashedEntryAsync();
        await _f.AddAsync(list, Model(2893208, "Plastic Toy World", Moved(Now.AddDays(5))), 3271224);
        _f.VersionIs(3289193, null);
        _f.VersionIs(3271224, Moved(Now.AddDays(5)));
        _f.HashFinds(Sha, Moved());

        await list.CheckDatesAsync();

        var e = list.Current.Entries.Single(x => x.ModelName == "Facial FLUX/KREA2");
        e.State.Should().Be(WaitState.Gone);
        e.VersionId.Should().Be(3289193);
        e.Note.Should().Be("This version is gone. The same file is on Civitai as \"Plastic Toy World — V1_Krea2\", which is already on your waitlist.");
        list.Current.Entries.Count(x => x.VersionId == 3271224).Should().Be(1);
    }

    [Fact]
    public async Task VersionGone_TheFollowedFile_SurvivesARestart()
    {
        var list = await WithHashedEntryAsync();
        _f.VersionIs(3289193, null);
        _f.HashFinds(Sha, Moved());

        await list.CheckDatesAsync();
        list.Dispose();

        var restored = Single(await _f.StartedAsync());
        (restored.VersionId, restored.ModelId, restored.FileName).Should().Be((3271224, 2893208, "new.safetensors"));
        restored.IsNsfw.Should().BeTrue();
        restored.Note.Should().Contain("Plastic Toy World");
    }

    [Fact]
    public async Task VersionGone_TheFollowedFile_KeepsItsNoteOnTheNextCheck()
    {
        // Review #624 of the old app: the row keeps the old names, so without the note "Open on Civitai" would open a model
        // the user never added, with nothing explaining why.
        var list = await WithHashedEntryAsync();
        _f.VersionIs(3289193, null);
        _f.VersionIs(3271224, Moved());
        _f.HashFinds(Sha, Moved());

        await list.CheckDatesAsync();
        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Free);
        Single(list).Note.Should().Be("The creator published this file again as \"Plastic Toy World — V1_Krea2\". Studio follows that one.");
    }

    [Fact]
    public async Task VersionGone_HashLookupFails_IsGone_NotCheckFailed()
    {
        // Review #624 of the old app: CheckFailed turns free once the old date has passed, which is wrong for a version
        // known to be gone.
        var list = await WithHashedEntryAsync();
        _f.Clock.Advance(TimeSpan.FromDays(3));
        _f.VersionIs(3289193, null);
        _f.Civitai.Setup(c => c.GetModelVersionByHashAsync(Sha, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("429 cooldown"));

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Gone);
        Single(list).IsFree.Should().BeFalse();
        Single(list).Note.Should().Be("This version is no longer on Civitai, and looking for its file elsewhere failed.");
        Single(list).LastCheckedAt.Should().Be(Now.AddDays(3));
    }

    [Fact]
    public async Task VersionGone_FollowedToAnSfwModel_StaysNsfw()
    {
        // PR #624 of the old app: NSFW at add time comes from the wider card rule, so a model-level nsfw=false must not
        // lower a known-NSFW entry.
        var list = await WithHashedEntryAsync(nsfw: true);
        _f.VersionIs(3289193, null);
        _f.HashFinds(Sha, Moved(modelNsfw: false));

        await list.CheckDatesAsync();

        Single(list).VersionId.Should().Be(3271224);
        Single(list).IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task VersionLookupFindsNothing_HashFindsTheSameVersion_IsGone()
    {
        // PR #624 review round 3 of the old app: the same id from the hash index is no rescue; the id endpoint just said
        // this version does not exist.
        var list = await WithHashedEntryAsync();
        _f.VersionIs(3289193, null);
        _f.HashFinds(Sha, Version(3289193, Now.AddDays(3), sha: Sha, fileName: "old.safetensors", modelId: 866273));

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Gone);
        Single(list).VersionId.Should().Be(3289193);
    }

    [Fact]
    public async Task AFollowedVersionGoneToo_TheNoteStillExplainsTheLink()
    {
        // PR #624 review round 3 of the old app: the row shows the original names while "Open on Civitai" opens the followed
        // model, so the note must keep saying where the entry points.
        var list = await WithHashedEntryAsync();
        _f.VersionIs(3289193, null);
        _f.HashFinds(Sha, Moved());
        await list.CheckDatesAsync();
        _f.VersionIs(3271224, null);
        _f.HashFinds(Sha, null);

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.Gone);
        Single(list).Note.Should().Be(
            "The creator published this file again as \"Plastic Toy World — V1_Krea2\". Studio follows that one. That one is gone too.");

        // Checked once more, the note does not grow.
        await list.CheckDatesAsync();
        Single(list).Note.Should().EndWith("Studio follows that one. That one is gone too.");
    }

    [Fact]
    public async Task ANetworkError_KeepsTheOldDate_AndTheLastCheck()
    {
        var list = await WithEntryAsync(days: 2);
        _f.Civitai.Setup(c => c.GetModelVersionAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("boom"));

        await list.CheckDatesAsync();

        Single(list).State.Should().Be(WaitState.CheckFailed);
        Single(list).FreeAt.Should().Be(Now.AddDays(2), "a flaky connection must not wipe the date");
        Single(list).LastCheckedAt.Should().BeNull();
    }

    [Fact]
    public async Task CheckDates_ChecksEveryEntry_AndCounts()
    {
        var list = await _f.StartedAsync();
        await _f.AddEarlyAccessAsync(list, 1, modelId: 1);
        await _f.AddEarlyAccessAsync(list, 2, modelId: 2);
        // Entry 1 is free now; entry 2 got a later date.
        _f.VersionIs(1, Free(1));
        _f.VersionIs(2, Version(2, Now.AddDays(30)));

        await list.CheckDatesAsync();

        list.Current.FreeCount.Should().Be(1);
        list.Current.Entries.Single(e => e.VersionId == 2).FreeAt.Should().Be(Now.AddDays(30));
        (await WaitlistFile.ReadAsync(_f.File, CancellationToken.None))!.Entries.Single(e => e.VersionId == 2).FreeAt
            .Should().Be(Now.AddDays(30), "the run saves at its end");
    }

    // ---- How many at once, too many requests, one run at a time ----

    private async Task<(CivitaiWaitlist List, List<TaskCompletionSource<CivitaiModelVersion?>> Asked, Func<int> Running, Func<int> MostAtOnce)> TwentyHeldAsync()
    {
        var list = await _f.StartedAsync();
        for (var i = 1; i <= 20; i++)
            await _f.AddEarlyAccessAsync(list, i, days: 2 + i);

        var asked = new List<TaskCompletionSource<CivitaiModelVersion?>>();
        var gate = asked;
        int running = 0, most = 0;
        _f.Civitai.Setup(c => c.GetModelVersionAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                var answer = new TaskCompletionSource<CivitaiModelVersion?>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (gate)
                {
                    asked.Add(answer);
                    running++;
                    most = Math.Max(most, running);
                }

                return answer.Task.ContinueWith(
                    t =>
                    {
                        lock (gate) running--;
                        return t;
                    },
                    TaskScheduler.Default).Unwrap();
            });
        return (list, asked, () => { lock (gate) return running; }, () => { lock (gate) return most; });
    }

    [Fact]
    public async Task Check_AsksAtMostThreeAtOnce()
    {
        var (list, asked, _, mostAtOnce) = await TwentyHeldAsync();

        var check = list.CheckDatesAsync();
        for (var answered = 0; answered < 20; answered++)
        {
            await Wait.Until(() => { lock (asked) return asked.Count > answered; }, $"question {answered + 1}");
            await Task.Delay(20);
            mostAtOnce().Should().BeLessThanOrEqualTo(3);
            TaskCompletionSource<CivitaiModelVersion?> next;
            lock (asked) next = asked[answered];
            next.SetResult(Version(answered + 1, Now.AddDays(40)));
        }

        await check;
        mostAtOnce().Should().Be(3);
        list.Current.Checking.Should().BeFalse();
    }

    [Fact]
    public async Task Check_TooManyRequests_KeepsTheDates()
    {
        var list = await _f.StartedAsync();
        for (var i = 1; i <= 20; i++)
            await _f.AddEarlyAccessAsync(list, i, days: 2 + i);
        var before = list.Current.Entries.ToDictionary(e => e.VersionId, e => e.FreeAt);
        _f.Civitai.Setup(c => c.GetModelVersionAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int id, string? _, CancellationToken _) =>
                id % 2 == 0 ? throw new CivitaiRateLimitedException("Too many requests.", TimeSpan.FromSeconds(30)) : Version(id, Now.AddDays(40)));

        await list.CheckDatesAsync();

        var after = list.Current;
        after.Checking.Should().BeFalse("the button is free again");
        after.Entries.Should().HaveCount(20);
        after.Entries.Where(e => e.VersionId % 2 == 0).Should().OnlyContain(e => e.State == WaitState.CheckFailed && e.FreeAt == before[e.VersionId]);
        after.Entries.Where(e => e.VersionId % 2 == 1).Should().OnlyContain(e => e.State == WaitState.Waiting && e.FreeAt == Now.AddDays(40));
    }

    [Fact]
    public async Task ASecondCheck_JoinsTheFirst()
    {
        var (list, asked, _, _) = await TwentyHeldAsync();
        var checkingSeen = false;
        list.Changed += () => checkingSeen |= list.Current.Checking;

        var first = list.CheckDatesAsync();
        var second = list.CheckDatesAsync();
        list.Current.Checking.Should().BeTrue();
        checkingSeen.Should().BeTrue();

        for (var answered = 0; answered < 20; answered++)
        {
            await Wait.Until(() => { lock (asked) return asked.Count > answered; }, $"question {answered + 1}");
            TaskCompletionSource<CivitaiModelVersion?> next;
            lock (asked) next = asked[answered];
            next.SetResult(Version(answered + 1, Now.AddDays(40)));
        }

        await Task.WhenAll(first, second);
        asked.Should().HaveCount(20, "the second call asked nothing of its own");
        list.Current.Checking.Should().BeFalse();
    }

    // ---- A missing picture (review round 1, finding C) ----

    private async Task<CivitaiWaitlist> WithOldEntryAsync(bool nsfw)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_f.OldFile)!);
        File.WriteAllText(_f.OldFile, $$"""
            [{"ModelId":77,"VersionId":500,"ModelName":"Old","VersionName":"v500","PreviewImageUrl":"https://image.civitai.com/x/old.jpeg",
              "IsNsfw":{{(nsfw ? "true" : "false")}},"EarlyAccessDeadline":"{{Now.AddDays(5):O}}","Status":"Waiting"}]
            """);
        var list = await _f.StartedAsync();
        Single(list).PictureUrl.Should().Be(nsfw ? "https://image.civitai.com/x/old.jpeg" : null);
        return list;
    }

    private static CivitaiModelVersion WithPictures(CivitaiModelVersion version, params (string Url, int Level)[] pictures) => version with
    {
        Images = [.. pictures.Select((p, i) => new CivitaiModelImage { Id = i + 1, Url = p.Url, NsfwLevel = p.Level, Width = 512, Height = 512, Type = "image" })],
    };

    [Fact]
    public async Task ACheck_FillsAMissingPicture_WithASafeOne()
    {
        var list = await WithOldEntryAsync(nsfw: false);
        _f.VersionIs(500, WithPictures(Version(500, Now.AddDays(14)),
            ("https://image.civitai.com/x/nsfw/original=true/1.jpeg", 8), ("https://image.civitai.com/x/safe/original=true/2.jpeg", 1)));

        await list.CheckDatesAsync();

        Single(list).PictureUrl.Should().Contain("/x/safe/").And.NotContain("original=true", "the small picture, as the offers make it");
    }

    [Fact]
    public async Task ACheck_NeverFillsAMissingPicture_WithAnNsfwOne()
    {
        var list = await WithOldEntryAsync(nsfw: false);
        _f.VersionIs(500, WithPictures(Version(500, Now.AddDays(14)), ("https://image.civitai.com/x/nsfw/original=true/1.jpeg", 8)));

        await list.CheckDatesAsync();

        Single(list).PictureUrl.Should().BeNull();
        Single(list).FreeAt.Should().Be(Now.AddDays(14), "the check itself was applied");
    }

    [Fact]
    public async Task ACheck_KeepsAPictureTheEntryHas()
    {
        var list = await WithOldEntryAsync(nsfw: true);
        _f.VersionIs(500, WithPictures(Version(500, Now.AddDays(14)), ("https://image.civitai.com/x/other/original=true/9.jpeg", 1)));

        await list.CheckDatesAsync();

        Single(list).PictureUrl.Should().Be("https://image.civitai.com/x/old.jpeg");
    }

    [Fact]
    public async Task ACheck_ThatFindsItGone_LeavesAMissingPictureEmpty()
    {
        var list = await WithOldEntryAsync(nsfw: false);
        _f.VersionIs(500, null);

        await list.CheckDatesAsync();

        Single(list).PictureUrl.Should().BeNull();
    }

    // ---- Review Focus 6, whole: twenty entries, some refused, some held ----

    [Fact]
    public async Task Check_TwentyEntries_SomeRefused_SomeHeld_AtMostThreeAtOnce_EachEndsWithAState()
    {
        var list = await _f.StartedAsync();
        for (var i = 1; i <= 20; i++)
            await _f.AddEarlyAccessAsync(list, i, days: 2 + i);
        var before = list.Current.Entries.ToDictionary(e => e.VersionId, e => e.FreeAt);

        var gate = new object();
        int running = 0, most = 0;
        var held = new List<(int Id, TaskCompletionSource<CivitaiModelVersion?> Answer)>();
        _f.Civitai.Setup(c => c.GetModelVersionAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((int id, string? _, CancellationToken _) =>
            {
                lock (gate)
                {
                    running++;
                    most = Math.Max(most, running);
                }

                async Task<CivitaiModelVersion?> Answer()
                {
                    try
                    {
                        if (id % 3 == 0)
                            throw new CivitaiRateLimitedException("Too many requests.", TimeSpan.FromSeconds(30));

                        if (id % 3 == 1)
                        {
                            var answer = new TaskCompletionSource<CivitaiModelVersion?>(TaskCreationOptions.RunContinuationsAsynchronously);
                            lock (gate) held.Add((id, answer));
                            return await answer.Task;
                        }

                        await Task.Yield();
                        return Version(id, Now.AddDays(40));
                    }
                    finally
                    {
                        lock (gate) running--;
                    }
                }

                return Answer();
            });

        var check = list.CheckDatesAsync();
        var released = 0;
        while (!check.IsCompleted)
        {
            await Task.Delay(20);
            lock (gate)
            {
                most.Should().BeLessThanOrEqualTo(3);
                for (; released < held.Count; released++)
                    held[released].Answer.SetResult(Version(held[released].Id, Now.AddDays(50)));
            }
        }

        await check;
        most.Should().BeLessThanOrEqualTo(3).And.BePositive();
        var after = list.Current;
        after.Checking.Should().BeFalse("the button is free again");
        after.Entries.Should().HaveCount(20);
        after.Entries.Where(e => e.VersionId % 3 == 0).Should().OnlyContain(e => e.State == WaitState.CheckFailed && e.FreeAt == before[e.VersionId]);
        after.Entries.Where(e => e.VersionId % 3 == 1).Should().OnlyContain(e => e.State == WaitState.Waiting && e.FreeAt == Now.AddDays(50));
        after.Entries.Where(e => e.VersionId % 3 == 2).Should().OnlyContain(e => e.State == WaitState.Waiting && e.FreeAt == Now.AddDays(40));
    }

    [Fact]
    public async Task ACheck_OfAnEmptyList_WritesNothing()
    {
        File.WriteAllText(_f.File, "{ cut off by a kill");
        var list = await _f.StartedAsync();

        await list.CheckDatesAsync();

        File.ReadAllText(_f.File).Should().Be("{ cut off by a kill");
    }
}
