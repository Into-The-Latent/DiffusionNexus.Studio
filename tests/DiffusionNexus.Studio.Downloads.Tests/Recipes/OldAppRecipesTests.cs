using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>
/// #49: the old app's recipes are brought over once (<see cref="OldAppRecipes"/>), each recipe folder Studio does not have yet,
/// as it is; the old folder is only read. Both folders are temp folders this test makes.
/// </summary>
public sealed class OldAppRecipesTests : IDisposable
{
    private static readonly DateTimeOffset PastedAt = new(2026, 10, 28, 9, 30, 0, TimeSpan.FromHours(2));

    private readonly string _temp = Directory.CreateTempSubdirectory("dn-old-recipes").FullName;
    private readonly string _old;
    private readonly string _new;
    private readonly RecipeStore _oldStore;

    public OldAppRecipesTests()
    {
        _old = Path.Combine(_temp, "old", "Recipes");
        _new = Path.Combine(_temp, "studio", "Recipes");
        _oldStore = new RecipeStore(_old);
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch { /* best-effort */ }
    }

    private static CivitaiImageRecipe Recipe(long id, string prompt = "a cat") => new(
        id,
        new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", Type = "image", BrowsingLevel = 1, Username = "someone" },
        1,
        null,
        new ImageRecipeData { Format = RecipeFileFormat.Png, Source = RecipeDataSource.SettingsText, Prompt = prompt },
        [],
        []);

    /// <summary>A recipe the old app saved: its json and a picture.</summary>
    private void OldRecipe(long id, bool kept = false, string picture = "original.png")
    {
        _oldStore.Save(Recipe(id), PastedAt);
        if (kept) _oldStore.SetKept([id], true);
        File.WriteAllBytes(Path.Combine(_oldStore.FolderFor(id), picture), [1, 2, 3, 4, 5]);
    }

    private static (int Copied, int AlreadyThere, int Skipped) Counts(OldAppRecipesResult result) =>
        (result.Copied, result.AlreadyThere, result.Skipped);

    private string Marker => Path.Combine(_new, OldAppRecipes.MarkerName);

    /// <summary>Every file and folder under the old root with its size and write time.</summary>
    private Dictionary<string, (long Size, DateTime Written)> Snapshot()
    {
        var root = new DirectoryInfo(Path.GetDirectoryName(_old)!);
        return root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories).ToDictionary(
            e => Path.GetRelativePath(root.FullName, e.FullName),
            // Asked of each entry itself: an enumeration's times come from the folder's index, which NTFS updates late.
            e => (e is FileInfo f ? f.Length : -1,
                e is FileInfo ? File.GetLastWriteTimeUtc(e.FullName) : Directory.GetLastWriteTimeUtc(e.FullName)));
    }

    [Fact]
    public async Task CopiesRecipeAndPicture_KeepsTheKeptFlag()
    {
        OldRecipe(1, kept: true);
        OldRecipe(2, picture: "original.webp");

        var result = await OldAppRecipes.CopyAsync(_old, _new);

        Counts(result).Should().Be((2, 0, 0));
        result.CopiedIds.Should().BeEquivalentTo([1L, 2L]);
        var store = new RecipeStore(_new);
        store.TryLoad(1)!.Saved!.Kept.Should().BeTrue();
        store.TryLoad(1)!.Saved!.PastedAt.Should().Be(PastedAt);
        store.TryLoad(2)!.Saved!.Kept.Should().BeFalse();
        File.ReadAllBytes(Path.Combine(_new, "1", "original.png")).Should().Equal(1, 2, 3, 4, 5);
        File.Exists(Path.Combine(_new, "2", "original.webp")).Should().BeTrue();
        File.ReadAllText(Path.Combine(_new, "1", "recipe.json")).Should().Be(File.ReadAllText(Path.Combine(_old, "1", "recipe.json")),
            "the JSON is copied as it is");
        File.Exists(Marker).Should().BeTrue();
        Directory.GetDirectories(_new).Select(Path.GetFileName).Should().BeEquivalentTo(["1", "2", ".staging"]);
        Directory.EnumerateFileSystemEntries(Path.Combine(_new, ".staging")).Should().BeEmpty("no staging folder is left behind");
    }

    [Fact]
    public async Task ARecipeStudioHas_IsNotOverwritten()
    {
        OldRecipe(1, kept: true);
        OldRecipe(2);
        new RecipeStore(_new).Save(Recipe(1, prompt: "Studio's own"), PastedAt.AddDays(1));

        var result = await OldAppRecipes.CopyAsync(_old, _new);

        Counts(result).Should().Be((1, 1, 0));
        var mine = new RecipeStore(_new).TryLoad(1)!.Saved!;
        mine.Recipe.Data.Prompt.Should().Be("Studio's own");
        mine.Kept.Should().BeFalse();
        File.Exists(Path.Combine(_new, "1", "original.png")).Should().BeFalse();
    }

    [Fact]
    public async Task AnUnreadableOne_IsStillCopied_AsItIs()
    {
        var folder = Path.Combine(_old, "3");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "recipe.json"), "{ not json");

        var result = await OldAppRecipes.CopyAsync(_old, _new);

        result.Copied.Should().Be(1);
        File.ReadAllText(Path.Combine(_new, "3", "recipe.json")).Should().Be("{ not json");
        new RecipeStore(_new).TryLoad(3)!.IsBroken.Should().BeTrue();
    }

    [Fact]
    public async Task HalfWrittenFiles_AreNotCopied()
    {
        OldRecipe(1);
        File.WriteAllText(Path.Combine(_old, "1", "recipe.json.tmp"), "{ half");
        File.WriteAllBytes(Path.Combine(_old, "1", "original.jpg.download"), [9]);
        // A recipe whose save never finished: only its temp file.
        Directory.CreateDirectory(Path.Combine(_old, "4"));
        File.WriteAllText(Path.Combine(_old, "4", "recipe.json.tmp"), "{ half");
        // A download that waits for its save, and folders that are no recipe's.
        Directory.CreateDirectory(Path.Combine(_old, ".staging", "5-abc"));
        File.WriteAllBytes(Path.Combine(_old, ".staging", "5-abc", "original.png"), [1]);
        Directory.CreateDirectory(Path.Combine(_old, "0042"));
        File.WriteAllText(Path.Combine(_old, "0042", "recipe.json"), "{}");
        Directory.CreateDirectory(Path.Combine(_old, "notes"));

        var result = await OldAppRecipes.CopyAsync(_old, _new);

        Counts(result).Should().Be((1, 0, 1));
        Directory.GetFiles(Path.Combine(_new, "1")).Select(Path.GetFileName).Should().BeEquivalentTo(["recipe.json", "original.png"]);
        Directory.Exists(Path.Combine(_new, "4")).Should().BeFalse();
        Directory.Exists(Path.Combine(_new, "5")).Should().BeFalse();
        Directory.Exists(Path.Combine(_new, "42")).Should().BeFalse();
        Directory.Exists(Path.Combine(_new, "0042")).Should().BeFalse();
        Directory.Exists(Path.Combine(_new, "notes")).Should().BeFalse();
    }

    [Fact]
    public async Task AFileOpenInTheCopiedFolder_ForAMoment_LeavesNothingOwed()
    {
        OldRecipe(1);
        FileStream? scanner = null;
        var tries = 0;
        try
        {
            // Another program (a virus scanner) opens the new file before the first try to move its folder, and lets go once
            // that try was refused.
            var result = await OldAppRecipes.CopyAsync(_old, _new, moving: staging =>
            {
                tries++;
                scanner?.Dispose();
                if (tries == 1)
                    scanner = new FileStream(Path.Combine(staging, "original.png"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            });

            tries.Should().BeGreaterThan(1, "Windows refuses the first try");
            result.OwedReasons.Should().BeEmpty();
            Counts(result).Should().Be((1, 0, 0));
        }
        finally
        {
            scanner?.Dispose();
        }

        File.ReadAllBytes(Path.Combine(_new, "1", "original.png")).Should().Equal(1, 2, 3, 4, 5);
        File.ReadAllText(Marker).Should().BeEmpty("nothing is left to bring over");
    }

    [Fact]
    public async Task TheOldFolder_IsNotChanged()
    {
        OldRecipe(1, kept: true);
        OldRecipe(2);
        File.WriteAllText(Path.Combine(_old, "2", "recipe.json.tmp"), "{ half");
        Directory.CreateDirectory(Path.Combine(_old, "3"));
        File.WriteAllText(Path.Combine(_old, "3", "recipe.json"), "{ not json");
        Directory.CreateDirectory(Path.Combine(_old, ".staging", "5-abc"));
        new RecipeStore(_new).Save(Recipe(2), PastedAt);
        var before = Snapshot();

        await OldAppRecipes.CopyAsync(_old, _new);

        Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task AFileTheOldAppHoldsOpen_IsStillRead()
    {
        OldRecipe(1);
        // The old app reading its picture at that moment (a thumbnail): shared read and write.
        using (new FileStream(Path.Combine(_old, "1", "original.png"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var result = await OldAppRecipes.CopyAsync(_old, _new);

            result.Copied.Should().Be(1);
        }
        File.Exists(Path.Combine(_new, "1", "original.png")).Should().BeTrue();
    }

    [Fact]
    public async Task ASecondRun_DoesNothing()
    {
        OldRecipe(1);
        await OldAppRecipes.CopyAsync(_old, _new);
        OldRecipe(2);

        var result = await OldAppRecipes.CopyAsync(_old, _new);

        Counts(result).Should().Be((0, 0, 0));
        Directory.Exists(Path.Combine(_new, "2")).Should().BeFalse();
    }

    [Fact]
    public async Task ADeletedRecipe_DoesNotComeBack()
    {
        OldRecipe(1);
        await OldAppRecipes.CopyAsync(_old, _new);
        new RecipeStore(_new).Delete([1]);

        await OldAppRecipes.CopyAsync(_old, _new);

        new RecipeStore(_new).LoadAll().Should().BeEmpty();
        Directory.Exists(Path.Combine(_old, "1")).Should().BeTrue();
    }

    [Fact]
    public async Task NoOldFolder_SetsTheMarker()
    {
        var result = await OldAppRecipes.CopyAsync(Path.Combine(_temp, "nothing", "Recipes"), _new);

        Counts(result).Should().Be((0, 0, 0));
        File.Exists(Marker).Should().BeTrue();
        Directory.Exists(Path.Combine(_temp, "nothing")).Should().BeFalse("the old place is never made");
    }

    [Fact]
    public async Task ARecipeHeldDuringTheCopy_IsOwed_AndComesOverAtTheNextStart()
    {
        OldRecipe(1);
        OldRecipe(2, kept: true);
        OldRecipe(3);

        OldAppRecipesResult first;
        // Another program holds recipe 2's picture so that nobody may read it, for a moment.
        using (new FileStream(Path.Combine(_old, "2", "original.png"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            first = await OldAppRecipes.CopyAsync(_old, _new);
        }

        Counts(first).Should().Be((2, 0, 1));
        first.OwedIds.Should().Equal(2L);
        File.ReadAllText(Marker).Trim().Should().Be("2");
        Directory.Exists(Path.Combine(_new, "2")).Should().BeFalse("never a half-copied recipe");
        new RecipeStore(_new).Delete([1]);

        var second = await OldAppRecipes.CopyAsync(_old, _new);

        Counts(second).Should().Be((1, 0, 0));
        second.CopiedIds.Should().Equal(2L);
        new RecipeStore(_new).TryLoad(2)!.Saved!.Kept.Should().BeTrue();
        File.ReadAllText(Marker).Should().BeEmpty("nothing is owed any more");
        Directory.Exists(Path.Combine(_new, "1")).Should().BeFalse("only owed ids are tried again: a deleted recipe does not come back");
        Counts(await OldAppRecipes.CopyAsync(_old, _new)).Should().Be((0, 0, 0));
    }

    [Fact]
    public async Task AnOwedRecipe_ThatIsGoneFromTheOldFolder_IsDropped()
    {
        Directory.CreateDirectory(_new);
        File.WriteAllText(Marker, "7\n8\n");
        OldRecipe(8);
        Directory.CreateDirectory(Path.Combine(_old, "9"));
        File.WriteAllText(Path.Combine(_old, "9", "recipe.json"), "{}");

        var result = await OldAppRecipes.CopyAsync(_old, _new);

        Counts(result).Should().Be((1, 0, 1));
        result.CopiedIds.Should().Equal(8L);
        File.ReadAllText(Marker).Should().BeEmpty();
        Directory.Exists(Path.Combine(_new, "9")).Should().BeFalse("only owed ids are tried");
    }

    [Fact]
    public async Task ADeletedRecipe_DoesNotComeBack_WhileOthersAreOwed()
    {
        OldRecipe(1);
        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await OldAppRecipes.CopyAsync(_old, _new);
        }
        new RecipeStore(_new).Delete([1]);

        await OldAppRecipes.CopyAsync(_old, _new);

        new RecipeStore(_new).LoadAll().Select(r => r.ImageId).Should().Equal(2L);
    }

    // ---------- review round 1: the marker is the one truth of what is still to bring over ----------

    private string[] StudioRecipeFolders() =>
        Directory.Exists(_new) ? [.. Directory.GetDirectories(_new).Select(Path.GetFileName).OfType<string>().Where(n => n.All(char.IsAsciiDigit)).Order()] : [];

    [Fact]
    public async Task TheMarker_NamesEveryId_BeforeTheFirstFolderArrives()
    {
        OldRecipe(2);
        OldRecipe(1);
        new RecipeStore(_new).Save(Recipe(3), PastedAt);
        OldRecipe(3);
        string? marker = null;
        string[]? folders = null;

        await OldAppRecipes.CopyAsync(_old, _new, starting: () =>
        {
            marker = File.ReadAllText(Marker);
            folders = StudioRecipeFolders();
        });

        marker.Should().Be("1\n2\n", "everything still to bring over, and only that");
        folders.Should().Equal("3");
        File.ReadAllText(Marker).Should().BeEmpty();
    }

    [Fact]
    public async Task AFirstMarkerThatCannotBeWritten_CopiesNothing()
    {
        OldRecipe(1);
        // A folder in the marker's place: the file cannot be written.
        Directory.CreateDirectory(Marker);
        var started = false;

        var run = async () => await OldAppRecipes.CopyAsync(_old, _new, starting: () => started = true);

        (await run.Should().ThrowAsync<Exception>()).Which.Should().Match(e => e is IOException || e is UnauthorizedAccessException);
        StudioRecipeFolders().Should().BeEmpty("no marker, nothing copied: the next start tries again");
        started.Should().BeFalse();
    }

    [Fact]
    public async Task AnInterruptedRun_LeavesAMarkerThatNamesExactlyTheRest()
    {
        OldRecipe(1);
        OldRecipe(2);
        OldRecipe(3);
        using var stop = new CancellationTokenSource();

        // The app closes right after the first recipe came over.
        var run = async () => await OldAppRecipes.CopyAsync(_old, _new, stop.Token, copied: id =>
        {
            if (id == 1) stop.Cancel();
        });

        await run.Should().ThrowAsync<OperationCanceledException>();
        StudioRecipeFolders().Should().Equal("1");
        File.ReadAllText(Marker).Should().Be("2\n3\n");
    }

    [Fact]
    public async Task InterruptedImport_ADeletedRecipe_DoesNotComeBack()
    {
        OldRecipe(1);
        OldRecipe(2);
        using var stop = new CancellationTokenSource();
        var first = async () => await OldAppRecipes.CopyAsync(_old, _new, stop.Token, copied: id =>
        {
            if (id == 1) stop.Cancel();
        });
        await first.Should().ThrowAsync<OperationCanceledException>();

        // The user deletes recipe 1 in Studio (Delete…, Yes); then the next start.
        new RecipeStore(_new).Delete([1]);
        var second = await OldAppRecipes.CopyAsync(_old, _new);

        second.CopiedIds.Should().Equal(2L);
        StudioRecipeFolders().Should().Equal("2");
        File.ReadAllText(Marker).Should().BeEmpty();
    }

    [Fact]
    public async Task AnOwedRecipe_PastedAndDeletedInStudio_DoesNotComeBack()
    {
        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await OldAppRecipes.CopyAsync(_old, _new)).OwedIds.Should().Equal(2L);
        }

        var studio = new RecipeStore(_new);
        studio.Save(Recipe(2, "pasted in Studio"), PastedAt.AddDays(1));
        studio.Delete([2]);
        File.ReadAllText(Marker).Should().BeEmpty("Studio's copy took it off, and the delete would have");

        await OldAppRecipes.CopyAsync(_old, _new);

        StudioRecipeFolders().Should().BeEmpty("a recipe deleted in Studio must not come back");
    }

    [Fact]
    public async Task ADeleteWhileTheImportRuns_DoesNotComeBack()
    {
        OldRecipe(1);
        OldRecipe(2);
        var studio = new RecipeStore(_new);

        // While recipe 1 lands, recipe 2 is pasted in Studio and deleted again: the import, on its way to 2, leaves it away.
        var result = await OldAppRecipes.CopyAsync(_old, _new, copied: id =>
        {
            if (id != 1) return;
            studio.Save(Recipe(2, "pasted in Studio"), PastedAt.AddDays(1));
            studio.Delete([2]);
        });

        result.CopiedIds.Should().Equal(1L);
        StudioRecipeFolders().Should().Equal("1");
        File.ReadAllText(Marker).Should().BeEmpty();
        Directory.EnumerateFileSystemEntries(Path.Combine(_new, ".staging")).Should().BeEmpty("its staged copy went");
    }

    [Fact]
    public async Task ADeleteWhoseMarkerCannotBeRewritten_KeepsTheRecipe_AndSaysWhy()
    {
        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await OldAppRecipes.CopyAsync(_old, _new);
        }
        // Studio has the owed id without a save (a save would take it off the marker itself, review round 2).
        StudioHasWithoutASave(2);
        var studio = new RecipeStore(_new);
        studio.Save(Recipe(3), PastedAt);

        long freed;
        IReadOnlyList<string> failures;
        // Another program holds the marker: it can be read, not replaced.
        using (new FileStream(Marker, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            freed = studio.Delete([2, 3], out failures);
        }

        StudioRecipeFolders().Should().Equal("2");
        freed.Should().BeGreaterThan(0, "recipe 3 is not on the marker and went");
        failures.Should().ContainSingle().Which.Should().Be(OldAppRecipes.ListProblemText);
        File.ReadAllText(Marker).Should().Be("2\n");
    }

    // ---------- review round 2 ----------

    private string NotWanted => Path.Combine(_new, OldAppRecipes.NotWantedName);

    private string LockFile => Path.Combine(_new, OldAppRecipes.LockName);

    /// <summary>The first start fails before it writes a marker (as the round-1 test does it: a folder in the marker's place).</summary>
    private async Task FirstStartFailsBeforeTheMarker()
    {
        Directory.CreateDirectory(Marker);
        var first = async () => await OldAppRecipes.CopyAsync(_old, _new);
        await first.Should().ThrowAsync<Exception>();
        Directory.Delete(Marker);
    }

    [Fact]
    public async Task ADeleteBeforeTheFirstMarker_DoesNotComeBackAtTheNextStart()
    {
        OldRecipe(7);
        await FirstStartFailsBeforeTheMarker();

        // Meanwhile in this session: the user pastes the same Civitai picture in Studio, then deletes it (Delete…, Yes).
        var studio = new RecipeStore(_new);
        studio.Save(Recipe(7, "pasted in Studio"), PastedAt.AddDays(1));
        studio.Delete([7], out var failures);
        failures.Should().BeEmpty();
        StudioRecipeFolders().Should().BeEmpty("the user deleted it");

        var second = await OldAppRecipes.CopyAsync(_old, _new);

        second.CopiedIds.Should().BeEmpty();
        StudioRecipeFolders().Should().BeEmpty("a recipe the user deleted in Studio does not come back");
        File.ReadAllText(Marker).Should().BeEmpty();
    }

    [Fact]
    public async Task TheFirstMarker_LeavesOutWhatWasNotWanted_AndTheListGoes()
    {
        OldRecipe(1);
        OldRecipe(2);
        OldRecipe(3);
        Directory.CreateDirectory(_new);
        File.WriteAllText(NotWanted, "2\n");
        string? marker = null;

        var result = await OldAppRecipes.CopyAsync(_old, _new, starting: () => marker = File.ReadAllText(Marker));

        marker.Should().Be("1\n3\n");
        result.CopiedIds.Should().Equal(1L, 3L);
        StudioRecipeFolders().Should().Equal("1", "3");
        File.Exists(NotWanted).Should().BeFalse("with a marker the list is read no more");
    }

    [Fact]
    public async Task ANotWantedListThatCannotGo_IsDeletedAtALaterStart()
    {
        OldRecipe(1);
        Directory.CreateDirectory(_new);
        File.WriteAllText(NotWanted, "1\n");

        // Another program holds the list without sharing delete: the marker is written all the same.
        using (new FileStream(NotWanted, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (await OldAppRecipes.CopyAsync(_old, _new)).CopiedIds.Should().BeEmpty();
        }
        File.ReadAllText(Marker).Should().BeEmpty();
        File.Exists(NotWanted).Should().BeTrue();

        await OldAppRecipes.CopyAsync(_old, _new);

        File.Exists(NotWanted).Should().BeFalse();
        StudioRecipeFolders().Should().BeEmpty();
    }

    /// <summary>A recipe folder in Studio's store written without a save (a save keeps its id away by itself).</summary>
    private void StudioHasWithoutASave(long id)
    {
        Directory.CreateDirectory(Path.Combine(_new, id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        File.WriteAllText(Path.Combine(_new, id.ToString(System.Globalization.CultureInfo.InvariantCulture), "recipe.json"), "{}");
    }

    [Fact]
    public async Task AnOwedRecipeStudioHas_Deleted_LeavesTheMarker_AndDoesNotComeBack()
    {
        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await OldAppRecipes.CopyAsync(_old, _new)).OwedIds.Should().Equal(2L);
        }
        StudioHasWithoutASave(2);

        new RecipeStore(_new).Delete([2], out var failures);

        failures.Should().BeEmpty();
        File.ReadAllText(Marker).Should().BeEmpty("the delete took it off first");
        await OldAppRecipes.CopyAsync(_old, _new);
        StudioRecipeFolders().Should().BeEmpty();
    }

    [Fact]
    public async Task DeletesBeforeTheFirstMarker_AddUp_WithoutDuplicates()
    {
        await FirstStartFailsBeforeTheMarker();
        foreach (var id in new long[] { 4, 9, 2 })
            StudioHasWithoutASave(id);
        var studio = new RecipeStore(_new);

        studio.Delete([4, 9], out var first);
        StudioHasWithoutASave(4);
        studio.Delete([4, 2], out var second);

        first.Should().BeEmpty();
        second.Should().BeEmpty();
        File.ReadAllText(NotWanted).Should().Be("4\n9\n2\n");
        StudioRecipeFolders().Should().BeEmpty();
    }

    [Fact]
    public async Task ADeleteBeforeTheFirstMarker_WhoseListCannotBeWritten_KeepsTheRecipe_AndSaysWhy()
    {
        OldRecipe(7);
        await FirstStartFailsBeforeTheMarker();
        StudioHasWithoutASave(7);
        var studio = new RecipeStore(_new);
        // A folder in the list's place: it cannot be written.
        Directory.CreateDirectory(NotWanted);

        studio.Delete([7], out var failures);

        failures.Should().ContainSingle().Which.Should().Be(OldAppRecipes.ListProblemText);
        StudioRecipeFolders().Should().Equal("7");
    }

    [Fact]
    public async Task Delete_WhenTheMarkerCannotBeRead_KeepsAll_AndSaysWhy()
    {
        OldRecipe(2);
        await OldAppRecipes.CopyAsync(_old, _new);
        var studio = new RecipeStore(_new);
        studio.Save(Recipe(3), PastedAt);

        IReadOnlyList<string> failures;
        long freed;
        using (new FileStream(Marker, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            freed = studio.Delete([2, 3], out failures);
        }

        StudioRecipeFolders().Should().Equal(["2", "3"], "a marker that cannot be read might name any of them");
        freed.Should().Be(0);
        failures.Should().HaveCount(2).And.OnlyContain(f => f == OldAppRecipes.ListProblemText);
    }

    [Fact]
    public async Task WhileAnotherStudioHoldsTheLock_ADeleteKeepsTheRecipe_AndSaysWhy()
    {
        OldRecipe(2);
        OldRecipe(3);
        using (new FileStream(Path.Combine(_old, "3", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await OldAppRecipes.CopyAsync(_old, _new)).OwedIds.Should().Equal(3L);
        }
        // Since round 3 only an id a list names needs the lock: recipe 3 is owed, and Studio has it without a save.
        StudioHasWithoutASave(3);
        var studio = new RecipeStore(_new) { LockAttempts = 2 };

        IReadOnlyList<string> failures;
        using (new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            studio.Delete([3], out failures);
        }

        failures.Should().ContainSingle().Which.Should().Be(OldAppRecipes.ListProblemText);
        StudioRecipeFolders().Should().Equal("2", "3");

        studio.Delete([3], out failures);

        failures.Should().BeEmpty("the lock is free again");
        StudioRecipeFolders().Should().Equal("2");
        File.ReadAllText(Marker).Should().BeEmpty();
        File.Exists(LockFile).Should().BeTrue("the lock file stays where it is");
        studio.LoadAll().Select(r => r.ImageId).Should().Equal(2L);
    }

    // Review round 3 of #49: an empty marker names nothing, so a delete and a paste need no lock file (another program
    // that holds it, a reader that shares nothing, a second Studio, never stops them).
    [Fact]
    public async Task WhileTheLockIsHeld_ADeleteAndAPaste_ThatNoListNames_DoNotAskForIt()
    {
        await OldAppRecipes.CopyAsync(null, _new);
        File.ReadAllText(Marker).Should().BeEmpty();
        var asks = 0;
        var studio = new RecipeStore(_new) { AskingLock = () => asks++ };

        IReadOnlyList<string> failures;
        using (new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            studio.Save(Recipe(5), PastedAt);
            studio.Delete([5], out failures);
        }

        failures.Should().BeEmpty();
        StudioRecipeFolders().Should().BeEmpty();
        asks.Should().Be(0, "nothing on the marker: the lock file is not asked");
    }

    [Fact]
    public async Task ALockHeldForAMoment_IsWaitedFor()
    {
        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await OldAppRecipes.CopyAsync(_old, _new);
        }
        StudioHasWithoutASave(2);
        var held = new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var asks = 0;
        // The other Studio lets go after the first ask: what "a moment later" is, without a clock.
        var studio = new RecipeStore(_new)
        {
            AskingLock = () =>
            {
                if (++asks == 2) held.Dispose();
            },
        };

        try
        {
            studio.Delete([2], out var failures);

            failures.Should().BeEmpty();
            asks.Should().Be(2, "the first ask met the other Studio's lock");
        }
        finally
        {
            held.Dispose();
        }
        StudioRecipeFolders().Should().BeEmpty();
        File.ReadAllText(Marker).Should().BeEmpty();
    }

    // Review round 3 of #49: while another Studio imports (it takes the lock once per recipe), a delete waits about a second.
    [Fact]
    public async Task TheLockIsAskedForAboutASecond_ThenTheDeleteSaysWhy()
    {
        ((OldAppRecipes.KeepAwayLockAttempts - 1) * 60).Should().BeInRange(900, 1100, "60 ms apart, about a second in all");
        new RecipeStore(_new).LockAttempts.Should().Be(OldAppRecipes.KeepAwayLockAttempts);

        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await OldAppRecipes.CopyAsync(_old, _new);
        }
        StudioHasWithoutASave(2);
        var asks = 0;
        var studio = new RecipeStore(_new) { LockAttempts = 3, AskingLock = () => asks++ };

        IReadOnlyList<string> failures;
        using (new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            studio.Delete([2], out failures);
        }

        asks.Should().Be(3);
        failures.Should().Equal(OldAppRecipes.ListProblemText);
        StudioRecipeFolders().Should().Equal("2");
    }

    // Mutation O9 of round 3: the importer's "take a settled id off" holds the lock file too.
    [Fact]
    public async Task WhileAnotherStudioHoldsTheLock_ASettledIdStaysOnTheMarker_AndTheNextStartTakesItOff()
    {
        OldRecipe(1);
        // A folder without a recipe.json: on the first marker, settled (nothing to copy) when its turn comes.
        Directory.CreateDirectory(Path.Combine(_old, "2"));
        FileStream? held = null;

        // The other Studio takes the lock once recipe 1 came over.
        await OldAppRecipes.CopyAsync(_old, _new, copied: _ =>
            held = new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));

        held!.Dispose();
        File.ReadAllText(Marker).Should().Be("2\n", "it could not be taken off without the lock");

        await OldAppRecipes.CopyAsync(_old, _new);

        File.ReadAllText(Marker).Should().BeEmpty();
        StudioRecipeFolders().Should().Equal("1");
    }

    // Mutation S2 of round 3: a save keeps its id away before it looks at the folder, so an old copy the importer moved in
    // before the save had the lock is found and merged, never written over as new.
    [Fact]
    public async Task ASave_KeepsItsIdAway_BeforeItLooksAtTheFolder()
    {
        OldRecipe(2, kept: true);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await OldAppRecipes.CopyAsync(_old, _new);
        }
        var moved = false;
        // The other Studio's importer, just before this save has the lock: it moves the old copy in and settles the id.
        var studio = new RecipeStore(_new)
        {
            AskingLock = () =>
            {
                if (moved) return;
                moved = true;
                Directory.CreateDirectory(Path.Combine(_new, "2"));
                File.Copy(Path.Combine(_old, "2", "recipe.json"), Path.Combine(_new, "2", "recipe.json"));
                File.WriteAllText(Marker, "");
            },
        };

        studio.Save(Recipe(2, "pasted in Studio"), PastedAt.AddDays(1));

        moved.Should().BeTrue();
        var saved = studio.TryLoad(2)!.Saved!;
        saved.Recipe.Data.Prompt.Should().Be("pasted in Studio");
        saved.Kept.Should().BeTrue("the old copy was found and merged, its flag kept");
    }

    [Fact]
    public async Task WhileAnotherStudioHoldsTheLock_AnImportStepLeavesItsIdOwed()
    {
        OldRecipe(1);
        OldRecipe(2);
        FileStream? held = null;

        // The other Studio takes the lock once the marker is written, while this one copies.
        var first = await OldAppRecipes.CopyAsync(_old, _new, starting: () =>
            held = new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));

        first.OwedIds.Should().Equal(1L, 2L);
        StudioRecipeFolders().Should().BeEmpty();
        held!.Dispose();
        File.ReadAllText(Marker).Should().Be("1\n2\n");
        Directory.EnumerateFileSystemEntries(Path.Combine(_new, ".staging")).Should().BeEmpty("their staged copies went");

        var second = await OldAppRecipes.CopyAsync(_old, _new);

        second.CopiedIds.Should().Equal(1L, 2L);
        File.ReadAllText(Marker).Should().BeEmpty();
    }

    [Fact]
    public async Task AFirstStartWhileAnotherStudioHoldsTheLock_CopiesNothing()
    {
        OldRecipe(1);
        Directory.CreateDirectory(_new);

        using (new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var run = async () => await OldAppRecipes.CopyAsync(_old, _new);
            await run.Should().ThrowAsync<IOException>();
        }

        File.Exists(Marker).Should().BeFalse("no marker, nothing copied: the next start tries again");
        StudioRecipeFolders().Should().BeEmpty();
    }

    [Fact]
    public async Task AnOwedRecipe_SavedInStudio_LeavesTheMarker_AndTheImportLeavesItAlone()
    {
        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await OldAppRecipes.CopyAsync(_old, _new)).OwedIds.Should().Equal(2L);
        }

        var studio = new RecipeStore(_new);
        studio.Save(Recipe(2, "pasted in Studio"), PastedAt.AddDays(1));

        File.ReadAllText(Marker).Should().BeEmpty("Studio's own copy wins");
        Counts(await OldAppRecipes.CopyAsync(_old, _new)).Should().Be((0, 0, 0));
        StudioRecipeFolders().Should().Equal("2");
        studio.TryLoad(2)!.Saved!.Recipe.Data.Prompt.Should().Be("pasted in Studio");
        File.Exists(Path.Combine(_new, "2", "original.png")).Should().BeFalse("nothing of the old copy came over or beside it");
    }

    [Fact]
    public async Task ARecipeSavedInStudioWhileTheImportRuns_StaysStudios()
    {
        OldRecipe(1);
        OldRecipe(2);
        var studio = new RecipeStore(_new);

        var result = await OldAppRecipes.CopyAsync(_old, _new, copied: id =>
        {
            if (id == 1) studio.Save(Recipe(2, "pasted in Studio"), PastedAt.AddDays(1));
        });

        result.CopiedIds.Should().Equal(1L);
        studio.TryLoad(2)!.Saved!.Recipe.Data.Prompt.Should().Be("pasted in Studio");
        File.Exists(Path.Combine(_new, "2", "original.png")).Should().BeFalse();
        File.ReadAllText(Marker).Should().BeEmpty();
        Directory.EnumerateFileSystemEntries(Path.Combine(_new, ".staging")).Should().BeEmpty();
    }

    [Fact]
    public async Task ASaveWhoseListCannotBeChanged_IsStillSaved()
    {
        OldRecipe(2);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await OldAppRecipes.CopyAsync(_old, _new);
        }

        var studio = new RecipeStore(_new);
        using (new FileStream(Marker, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            studio.Save(Recipe(2, "pasted in Studio"), PastedAt);
        }

        studio.TryLoad(2)!.Saved!.Recipe.Data.Prompt.Should().Be("pasted in Studio");
        File.ReadAllText(Marker).Should().Be("2\n");
    }

    // ---------- review round 3 ----------

    [Fact]
    public async Task ASaveThatFails_PutsTheOwedIdBack_AndTheNextStartBringsItOver()
    {
        OldRecipe(2, kept: true);
        using (new FileStream(Path.Combine(_old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await OldAppRecipes.CopyAsync(_old, _new)).OwedIds.Should().Equal(2L);
        }

        // The save fails: a file where its folder goes (stands for any failing write: a held temp file, a full disk).
        var blocker = Path.Combine(_new, "2");
        File.WriteAllText(blocker, "x");
        var studio = new RecipeStore(_new);
        var save = () => studio.Save(Recipe(2, "pasted in Studio"), PastedAt.AddDays(1));
        save.Should().Throw<IOException>();
        File.ReadAllText(Marker).Should().Be("2\n", "the failed save gave the id back");
        File.Delete(blocker);

        var next = await OldAppRecipes.CopyAsync(_old, _new);

        next.CopiedIds.Should().Equal(2L);
        StudioRecipeFolders().Should().Equal("2");
        studio.TryLoad(2)!.Saved!.Kept.Should().BeTrue("the old app's copy came over, with its flag");
    }

    [Fact]
    public async Task ASaveThatFailsBeforeTheFirstMarker_TakesItsIdOffTheNotWantedList_AndTheNextStartBringsItOver()
    {
        OldRecipe(2);
        OldRecipe(5);
        await FirstStartFailsBeforeTheMarker();
        StudioHasWithoutASave(5);
        var studio = new RecipeStore(_new);
        studio.Delete([5], out _);
        File.ReadAllText(NotWanted).Should().Be("5\n");

        var blocker = Path.Combine(_new, "2");
        File.WriteAllText(blocker, "x");
        var save = () => studio.Save(Recipe(2, "pasted in Studio"), PastedAt.AddDays(1));
        save.Should().Throw<IOException>();
        File.ReadAllText(NotWanted).Should().Be("5\n", "only what the failed save added went again");
        File.Delete(blocker);

        var next = await OldAppRecipes.CopyAsync(_old, _new);

        next.CopiedIds.Should().Equal(2L);
        StudioRecipeFolders().Should().Equal("2");
    }

    [Theory]
    [InlineData(false, @"D:\Backup\Data\Diffusion_Nexus-core.db", @"C:\Users\x\AppData\Local\DiffusionNexus\Recipes")]
    [InlineData(true, @"E:\Temp\studio49\oldapp\Data\Diffusion_Nexus-core.db", @"E:\Temp\studio49\oldapp\Recipes")]
    [InlineData(true, @"C:\Users\x\AppData\Local\DiffusionNexus\Data\Diffusion_Nexus-core.db", null)]
    [InlineData(true, @"\\server\share\old\Data\Diffusion_Nexus-core.db", null)]
    [InlineData(true, "", null)]
    public void OldRoot_FollowsTheWaitlistsRule(bool ownDataFolder, string database, string? expected)
    {
        // One rule for the waitlist and the recipes (OldAppFolder): a run with its own data folder never reads the old app's
        // usual place.
        OldAppRecipes.OldRoot(database, ownDataFolder, @"C:\Users\x\AppData\Local").Should().Be(expected);
    }

    [Fact]
    public async Task NoOldRootAtAll_SetsTheMarker()
    {
        var result = await OldAppRecipes.CopyAsync(null, _new);

        Counts(result).Should().Be((0, 0, 0));
        File.Exists(Marker).Should().BeTrue();
    }
}
