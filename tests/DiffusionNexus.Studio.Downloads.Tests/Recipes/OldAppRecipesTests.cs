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
        File.ReadAllText(Marker).Should().BeEmpty("the delete took it off first");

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
        var studio = new RecipeStore(_new);
        studio.Save(Recipe(2, "pasted in Studio"), PastedAt);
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
        failures.Should().ContainSingle().Which.Should().StartWith("The list of old recipes still to bring over could not be changed (");
        File.ReadAllText(Marker).Should().Be("2\n");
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
