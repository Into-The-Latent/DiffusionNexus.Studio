using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Services.Comparing;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Comparing;

/// <summary>What the Image Comparer has open, and what is on its stage (#113).</summary>
public sealed class ComparerSessionTests : IDisposable
{
    private readonly ComparerBench _bench = new();

    private ComparerSession Session => _bench.Session;

    private ComparerState State => _bench.State;

    public void Dispose() => _bench.Dispose();

    private static ComparerSide Before => ComparerSide.Before;

    private static ComparerSide After => ComparerSide.After;

    // ---------- sources ----------

    [Fact]
    public void AtTheStart_NothingIsOpen()
    {
        State.IsEmpty.Should().BeTrue();
        State.Pairs.Should().BeEmpty();
        _bench.Stage.Should().Be("- > -");
    }

    [Theory]
    [InlineData(ComparerSide.Before)]
    [InlineData(ComparerSide.After)]
    public async Task TheFirstDataset_FillsBothSides_WithItsNewestVersionAsAfter(ComparerSide side)
    {
        _bench.Version("Portraits", 1, "a", "b", "old").Version("Portraits", 2, "a", "b").Version("Portraits", 3, "a", "b", "new");

        await Session.ChooseDatasetAsync(side, "Portraits");

        State.Before!.Source.Should().Be(new DatasetSource("Portraits", 2));
        State.After!.Source.Should().Be(new DatasetSource("Portraits", 3));
        State.After.Pictures.Should().Be(3);
        _bench.Pairs.Should().Be("a>a, b>b");
        _bench.Stage.Should().Be("Portraits V2/a > Portraits V3/a");
        (State.Index, State.IsPair, State.Unpaired, State.ShowsAll).Should().Be((0, true, 1, false));
    }

    [Fact]
    public async Task TheFirstDataset_TakesTheVersionItWasMadeFrom()
    {
        _bench.Version("Portraits", 1, "a").Version("Portraits", 2, "a").Version("Portraits", 3, "a");
        _bench.Files.Settings("Portraits", """{ "VersionBranchedFrom": { "3": 1 } }""");

        await Session.ChooseDatasetAsync(Before, "Portraits");

        State.Before!.Source.Should().Be(new DatasetSource("Portraits", 1));
        State.After!.Source.Should().Be(new DatasetSource("Portraits", 3));
    }

    [Fact]
    public async Task TheFirstDataset_SkipsVersionsWithoutPictures()
    {
        _bench.Version("Portraits", 1, "a").Version("Portraits", 2, "a").Version("Portraits", 3);
        Directory.CreateDirectory(_bench.Files.PathOf("Portraits", "V3"));

        await Session.ChooseDatasetAsync(Before, "Portraits");

        State.Before!.Source.Should().Be(new DatasetSource("Portraits", 1));
        State.After!.Source.Should().Be(new DatasetSource("Portraits", 2));
    }

    [Fact]
    public async Task ADatasetWithOneVersion_IsBothSides_AndItsResultsArePairs()
    {
        _bench.Version("Portraits", 1, "a", "a_upscaled", "b");

        await Session.ChooseDatasetAsync(Before, "Portraits");

        State.After!.Source.Should().Be(State.Before!.Source);
        _bench.Pairs.Should().Be("a>a_upscaled");
        State.Unpaired.Should().Be(1);
    }

    [Fact]
    public async Task TheFirstFolder_IsBothSides_AndTheNextChoiceIsOneSide()
    {
        var first = _bench.Folder("first", "x", "x_edited_001", "y");
        var second = _bench.Folder("second", "x", "y");
        await Session.ChooseFolderAsync(After, first);
        _bench.Pairs.Should().Be("x>x_edited_001");

        await Session.ChooseFolderAsync(After, second);

        State.Before!.Source.Should().Be(new FolderSource(first));
        State.After!.Source.Should().Be(new FolderSource(second));
        _bench.Pairs.Should().Be("x>x, x_edited_001>x, y>y");
        _bench.Stage.Should().StartWith("first/").And.Contain("> second/");
    }

    [Fact]
    public async Task AnotherDatasetOnOneSide_StartsWithItsNewestVersion()
    {
        _bench.Version("Portraits", 1, "a").Version("Portraits", 2, "a").Version("Other", 1, "a").Version("Other", 2, "a");
        await Session.ChooseDatasetAsync(Before, "Portraits");

        await Session.ChooseDatasetAsync(Before, "Other");

        State.Before!.Source.Should().Be(new DatasetSource("Other", 2));
        State.After!.Source.Should().Be(new DatasetSource("Portraits", 2));
        await Session.ChooseDatasetAsync(Before, "Other", 1);
        State.Before!.Source.Should().Be(new DatasetSource("Other", 1));
    }

    [Fact]
    public async Task AnotherVersion_StaysOnThePicture()
    {
        _bench.Version("P", 1, "a", "b", "c").Version("P", 2, "a", "b", "c").Version("P", 3, "b", "c", "d");
        await Session.ChooseDatasetAsync(Before, "P", 1);
        await Session.ChooseDatasetAsync(After, "P", 2);
        await Session.ChooseDatasetAsync(Before, "P", 1);
        Session.Step(CompareStep.Next);
        _bench.Stage.Should().Be("P V1/b > P V2/b");

        await Session.ChooseDatasetAsync(After, "P", 3);
        _bench.Stage.Should().Be("P V1/b > P V3/b");

        await Session.ChooseDatasetAsync(Before, "P", 2);
        _bench.Stage.Should().Be("P V2/b > P V3/b");
    }

    [Fact]
    public async Task AFolderWithoutPictures_SaysSo_AndChangesNothing()
    {
        await Session.ChooseFolderAsync(Before, _bench.Folder("full", "x", "x_upscaled"));
        var empty = _bench.Folder("empty");
        File.WriteAllText(Path.Combine(empty, "notes.txt"), "x");
        var before = State;

        await Session.ChooseFolderAsync(After, empty);

        State.Notice.Should().Be("No pictures in this folder.");
        (State.Before, State.After, State.Pairs).Should().Be((before.Before, before.After, before.Pairs));
        State.IsReading.Should().BeFalse();
        Session.Step(CompareStep.Next);
        State.Notice.Should().BeNull();
    }

    [Fact]
    public async Task AFolderThatCannotBeRead_SaysSo_AndIsInTheLog()
    {
        await Session.ChooseFolderAsync(Before, Path.Combine(_bench.Files.Other, "gone-place"));

        State.IsEmpty.Should().BeTrue();
        State.Notice.Should().Be("This folder cannot be read.");
        _bench.Log.Line("*could not be read*").Level.Should().Be(LineLevel.Warning);
        _bench.Log.NoMessageHolds("gone-place");
    }

    // Review Focus 4.
    [Fact]
    public async Task TheLastChoiceWins_WhateverIsReadFirst()
    {
        var (slow, fast) = (_bench.Folder("slow", "s", "s_upscaled"), _bench.Folder("fast", "f", "f_upscaled"));
        using var gate = new ManualResetEventSlim();
        Session.ReadFolder = folder =>
        {
            if (folder == slow) gate.Wait(PatientWaits.Guard);
            return ComparerFolder.Read(folder);
        };

        var first = Session.ChooseFolderAsync(Before, slow);
        State.IsReading.Should().BeTrue();
        await Session.ChooseFolderAsync(Before, fast);
        State.IsReading.Should().BeFalse();
        gate.Set();
        await first;

        _bench.Pairs.Should().Be("f>f_upscaled");
        State.Before!.Source.Should().Be(new FolderSource(fast));
    }

    // The user chose something for either side: the slow one is not lost, whether it is there first or last.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AChoiceForEachSide_BothCount_WhateverIsReadFirst(bool isEmpty, bool isFirstSlow)
    {
        var (a, b, c) = (_bench.Folder("a", "x"), _bench.Folder("b", "x"), _bench.Folder("c", "x"));
        if (!isEmpty) await Session.ChooseFolderAsync(Before, a);
        using var gate = new ManualResetEventSlim();
        var slow = isFirstSlow ? b : c;
        Session.ReadFolder = folder =>
        {
            if (folder == slow) gate.Wait(PatientWaits.Guard);
            return ComparerFolder.Read(folder);
        };

        var forBefore = Session.ChooseFolderAsync(Before, b);
        var forAfter = Session.ChooseFolderAsync(After, c);
        await (isFirstSlow ? forAfter : forBefore);
        State.IsReading.Should().BeTrue("the other one is still being read");
        gate.Set();
        await Task.WhenAll(forBefore, forAfter);

        _bench.Stage.Should().Be("b/x > c/x");
        State.IsReading.Should().BeFalse();
    }

    // The first choice of an empty comparer fills both sides; the user corrects it before it is there.
    [Fact]
    public async Task AFirstChoice_CorrectedOnItsOwnSide_FillsBothSides()
    {
        var (slow, right) = (_bench.Folder("slow", "x"), _bench.Folder("right", "y", "y_upscaled"));
        using var gate = new ManualResetEventSlim();
        Session.ReadFolder = folder =>
        {
            if (folder == slow) gate.Wait(PatientWaits.Guard);
            return ComparerFolder.Read(folder);
        };

        var wrong = Session.ChooseFolderAsync(After, slow);
        await Session.ChooseFolderAsync(After, right);
        gate.Set();
        await wrong;

        (State.Before!.Source, State.After!.Source).Should().Be((new FolderSource(right), new FolderSource(right)));
        _bench.Pairs.Should().Be("y>y_upscaled");
    }

    [Fact]
    public async Task ASwapWhileASideIsRead_TakesTheChoiceAlong()
    {
        var (a, b, c) = (_bench.Folder("a", "x"), _bench.Folder("b", "x"), _bench.Folder("c", "x"));
        await Session.ChooseFolderAsync(Before, a);
        await Session.ChooseFolderAsync(After, b);
        using var gate = new ManualResetEventSlim();
        Session.ReadFolder = folder =>
        {
            gate.Wait(PatientWaits.Guard);
            return ComparerFolder.Read(folder);
        };

        var late = Session.ChooseFolderAsync(Before, c);
        Session.Swap();
        gate.Set();
        await late;

        _bench.Stage.Should().Be("b/x > c/x");
    }

    [Fact]
    public async Task Clear_EmptiesEverything_AlsoWhatIsStillBeingRead()
    {
        var folder = _bench.Folder("one", "x", "x_upscaled");
        await Session.ChooseFolderAsync(Before, folder);
        using var gate = new ManualResetEventSlim();
        Session.ReadFolder = f =>
        {
            gate.Wait(PatientWaits.Guard);
            return ComparerFolder.Read(f);
        };
        var late = Session.ChooseFolderAsync(After, folder);

        Session.Clear();
        gate.Set();
        await late;

        State.IsEmpty.Should().BeTrue();
        State.IsReading.Should().BeFalse();
        State.Pairs.Should().BeEmpty();
        _bench.Stage.Should().Be("- > -");
        Directory.GetFiles(folder).Should().HaveCount(2);
    }

    [Fact]
    public async Task Swap_TurnsSourcesPairsAndStage_AndBackAgain()
    {
        _bench.Version("P", 1, "a", "b").Version("P", 2, "a", "b");
        await Session.ChooseDatasetAsync(Before, "P");
        Session.Step(CompareStep.Next);

        Session.Swap();
        State.Before!.Source.Should().Be(new DatasetSource("P", 2));
        _bench.Stage.Should().Be("P V2/b > P V1/b");

        Session.Swap();
        _bench.Stage.Should().Be("P V1/b > P V2/b");
    }

    [Fact]
    public async Task Swap_OfOnePlace_TurnsThePairs()
    {
        await Session.ChooseFolderAsync(Before, _bench.Folder("one", "x", "x_upscaled", "y", "y_upscaled"));
        Session.Step(CompareStep.Next);

        Session.Swap();

        _bench.Pairs.Should().Be("x_upscaled>x, y_upscaled>y");
        _bench.Stage.Should().Be("one/y_upscaled > one/y");
        State.Index.Should().Be(1);
    }

    // Which pictures belong together is not asked again: the pairs are only turned.
    [Fact]
    public async Task Swap_OfTwoPlaces_KeepsEveryPair_AndTheirOrder()
    {
        var (one, two) = (_bench.Folder("one", "x", "y", "z_upscaled"), _bench.Folder("two", "x", "a_upscaled", "z"));
        ComparerBench.Picture(Path.Combine(two, "x.webp"));
        await Session.ChooseFolderAsync(Before, one);
        await Session.ChooseFolderAsync(After, two);
        _bench.Pairs.Should().Be("x>x, x>x, z_upscaled>z");
        Session.Step(CompareStep.Next);

        Session.Swap();

        _bench.Pairs.Should().Be("x>x, x>x, z>z_upscaled");
        (State.IsPair, State.Index, State.ShownBefore!.Media.Name).Should().Be((true, 1, "x.webp"));
        (_bench.BeforeRow, _bench.AfterRow).Should().Be(("a_upscaled?, x, x, z", "y?, x, z_upscaled"));
        State.Unpaired.Should().Be(2);
    }

    [Fact]
    public async Task Videos_AreLeftOut_AndCountedOnceWhenBothSidesAreOnePlace()
    {
        var folder = _bench.Folder("one", "x", "x_upscaled");
        File.WriteAllText(Path.Combine(folder, "clip.mp4"), "video");

        await Session.ChooseFolderAsync(Before, folder);
        State.Videos.Should().Be(1);

        await Session.ChooseFolderAsync(After, _bench.Folder("two", "x"));
        State.Videos.Should().Be(1);
    }

    // ---------- stepping and searching ----------

    [Fact]
    public async Task Step_StopsAtTheEnds()
    {
        _bench.Version("P", 1, "a", "b", "c").Version("P", 2, "a", "b", "c");
        await Session.ChooseDatasetAsync(Before, "P");

        Session.Step(CompareStep.Previous);
        State.Index.Should().Be(0);
        Session.Step(CompareStep.Last);
        State.Index.Should().Be(2);
        Session.Step(CompareStep.Next);
        State.Index.Should().Be(2);
        Session.Step(CompareStep.First);
        _bench.Stage.Should().Be("P V1/a > P V2/a");
        Session.Open(State.Pairs[1]);
        _bench.Stage.Should().Be("P V1/b > P V2/b");
    }

    [Fact]
    public async Task ASearch_NarrowsTheStrip_AndLeavesTheStage()
    {
        _bench.Version("P", 1, "cat_1", "dog_1", "cat_2", "dog_2").Version("P", 2, "cat_1", "dog_1", "cat_2", "dog_2");
        await Session.ChooseDatasetAsync(Before, "P");

        Session.SearchFor("DOG");

        _bench.Listed.Should().Be("dog_1>dog_1, dog_2>dog_2");
        State.Pairs.Should().HaveCount(4);
        _bench.Stage.Should().Be("P V1/cat_1 > P V2/cat_1");
        State.Index.Should().Be(-1);

        Session.Step(CompareStep.Next);
        _bench.Stage.Should().Be("P V1/dog_1 > P V2/dog_1");
        State.Index.Should().Be(0);
        Session.SearchFor("");
        State.Index.Should().Be(2);
    }

    [Fact]
    public async Task ASearch_FindsAPairByEitherName_AndNarrowsTheRowsToo()
    {
        await Session.ChooseFolderAsync(Before, _bench.Folder("one", "x", "x_upscaled", "y", "y_edited"));

        Session.SearchFor("edited");

        _bench.Listed.Should().Be("y>y_edited");
        _bench.BeforeRow.Should().Be("y_edited");
    }

    // ---------- by hand ----------

    [Fact]
    public async Task WithoutAnyPair_AllPicturesOpen_WithTheFirstTwo()
    {
        await Session.ChooseFolderAsync(Before, _bench.Folder("one", "x", "y", "z"));

        (State.ShowsAll, State.Index, State.IsPair, State.CanAdd).Should().Be((true, -1, false, true));
        _bench.Stage.Should().Be("one/x > one/y");
        _bench.BeforeRow.Should().Be("x?, y?, z?");
        State.Unpaired.Should().Be(3);

        await Session.ChooseFolderAsync(After, _bench.Folder("two", "y"));
        State.ShowsAll.Should().BeFalse();
        _bench.Stage.Should().Be("one/y > two/y");
    }

    [Fact]
    public async Task ByHand_TwoPicturesBecomeAPair_InPlaceOfTheAutomaticOne()
    {
        _bench.Version("P", 1, "a", "b", "left").Version("P", 2, "a", "b", "right");
        await Session.ChooseDatasetAsync(Before, "P");
        Session.ShowAllPictures(true);
        _bench.BeforeRow.Should().Be("left?, a, b");
        _bench.AfterRow.Should().Be("right?, a, b");

        Session.Pick(Before, State.BeforePictures[0]);
        _bench.Stage.Should().Be("P V1/left > P V2/a");
        (State.IsPair, State.CanAdd, State.Index).Should().Be((false, true, -1));
        Session.AddPair();

        _bench.Pairs.Should().Be("left>a, b>b");
        State.Pairs[0].IsByHand.Should().BeTrue();
        (State.IsPair, State.CanAdd, State.Index).Should().Be((true, false, 0));
        _bench.BeforeRow.Should().Be("a?, left, b");
        State.Unpaired.Should().Be(2);
    }

    [Fact]
    public async Task ByHand_ThePairsOwnPictures_AreThatPair()
    {
        _bench.Version("P", 1, "a", "b").Version("P", 2, "a", "b");
        await Session.ChooseDatasetAsync(Before, "P");

        Session.Pick(Before, State.BeforePictures.Single(p => p.Media.Name == "b.png"));
        State.IsPair.Should().BeFalse();
        Session.Pick(After, State.AfterPictures.Single(p => p.Media.Name == "b.png"));

        (State.IsPair, State.Index).Should().Be((true, 1));
    }

    [Fact]
    public async Task ByHand_OnePictureOnBothSides_CannotBeAdded()
    {
        await Session.ChooseFolderAsync(Before, _bench.Folder("one", "x", "y"));

        Session.Pick(After, State.AfterPictures[0]);

        _bench.Stage.Should().Be("one/x > one/x");
        State.CanAdd.Should().BeFalse();
    }

    [Fact]
    public async Task APairByHand_StaysAtAReread_AndGoesWithAnotherSource()
    {
        var (one, two) = (_bench.Folder("one", "x", "left"), _bench.Folder("two", "x", "right"));
        await Session.ChooseFolderAsync(Before, one);
        await Session.ChooseFolderAsync(After, two);
        Session.Pick(Before, State.BeforePictures.Single(p => p.Media.Name == "left.png"));
        Session.Pick(After, State.AfterPictures.Single(p => p.Media.Name == "right.png"));
        Session.AddPair();
        _bench.Pairs.Should().Be("left>right, x>x");

        await Session.RefreshAsync();
        _bench.Pairs.Should().Be("left>right, x>x");
        Session.Swap();
        _bench.Pairs.Should().Be("right>left, x>x");
        Session.Swap();

        await Session.ChooseFolderAsync(Before, _bench.Folder("three", "x", "left"));
        _bench.Pairs.Should().Be("x>x");
    }

    [Fact]
    public async Task APairByHand_ThatCorrectedAnother_StaysCorrectedAfterASwap()
    {
        _bench.Version("P", 1, "a", "b", "left").Version("P", 2, "a", "b");
        await Session.ChooseDatasetAsync(Before, "P");
        Session.Pick(Before, State.BeforePictures.Single(p => p.Media.Name == "left.png"));
        Session.AddPair();
        _bench.Pairs.Should().Be("left>a, b>b");

        Session.Swap();
        _bench.Pairs.Should().Be("a>left, b>b");
        await Session.RefreshAsync();
        _bench.Pairs.Should().Be("a>left, b>b");

        Session.Swap();
        _bench.Pairs.Should().Be("left>a, b>b");
    }

    // One result has one original, whichever side it is on.
    [Fact]
    public async Task APairByHand_MadeAfterASwap_ReplacesTheOneItsResultWasIn()
    {
        _bench.Version("P", 1, "a", "b", "left").Version("P", 2, "a", "b");
        await Session.ChooseDatasetAsync(Before, "P");
        Session.Swap();
        Session.Pick(After, State.AfterPictures.Single(p => p.Media.Name == "left.png"));
        _bench.Stage.Should().Be("P V2/a > P V1/left");

        Session.AddPair();
        _bench.Pairs.Should().Be("a>left, b>b");
        (State.IsPair, State.Index).Should().Be((true, 0));

        Session.Swap();
        _bench.Pairs.Should().Be("left>a, b>b");
    }

    [Fact]
    public async Task Step_FromTwoByHand_GoesBackToTheLastPair()
    {
        _bench.Version("P", 1, "a", "b", "c").Version("P", 2, "a", "b", "c");
        await Session.ChooseDatasetAsync(Before, "P");
        Session.Step(CompareStep.Next);
        Session.Pick(After, State.AfterPictures.Single(p => p.Media.Name == "c.png"));

        Session.Step(CompareStep.Next);

        _bench.Stage.Should().Be("P V1/b > P V2/b");
    }

    // ---------- dropping ----------

    [Fact]
    public async Task DroppingTwoPictures_IsAPair_WhateverTheirNames()
    {
        var folder = _bench.Folder("one", "newer", "older");
        File.SetLastWriteTimeUtc(Path.Combine(folder, "older.png"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        await Session.DropAsync(After, [Path.Combine(folder, "newer.png"), Path.Combine(folder, "older.png")]);

        _bench.Pairs.Should().Be("older>newer");
        State.Unpaired.Should().Be(0);
        Session.Swap();
        _bench.Pairs.Should().Be("newer>older");
    }

    [Fact]
    public async Task DroppingAFolderOnAnEmptyComparer_IsThatFolder_AndANewUpscaleAppears()
    {
        var folder = _bench.Folder("one", "x", "x_upscaled", "y");
        await Session.DropAsync(Before, [folder]);
        State.After!.Source.Should().Be(new FolderSource(folder));

        ComparerBench.Picture(Path.Combine(folder, "a_new.png"));
        ComparerBench.Picture(Path.Combine(folder, "a_new_upscaled.png"));
        await Session.RefreshAsync();

        _bench.Pairs.Should().Be("a_new>a_new_upscaled, x>x_upscaled");
        _bench.Stage.Should().Be("one/x > one/x_upscaled");
        State.Index.Should().Be(1);
    }

    [Fact]
    public async Task DroppingOnAFilledComparer_ChangesThatSideAlone()
    {
        _bench.Version("P", 1, "a", "b").Version("P", 2, "a", "b");
        await Session.ChooseDatasetAsync(Before, "P");
        var folder = _bench.Folder("one", "a_edited", "b_edited");

        await Session.DropAsync(After, [Path.Combine(folder, "a_edited.png"), Path.Combine(folder, "b_edited.png")]);
        State.Before!.Source.Should().Be(new DatasetSource("P", 1));
        _bench.Pairs.Should().Be("a>a_edited, b>b_edited");

        await Session.DropAsync(Before, [folder]);
        State.Before!.Source.Should().Be(new FolderSource(folder));
    }

    [Fact]
    public async Task OnePictureOnEachSide_IsAlwaysAPair()
    {
        var folder = _bench.Folder("one", "x", "y", "z");
        await Session.ChooseFolderAsync(Before, folder);

        await Session.DropAsync(Before, [Path.Combine(folder, "x.png")]);
        await Session.DropAsync(After, [Path.Combine(folder, "z.png")]);

        _bench.Pairs.Should().Be("x>z");
        State.ShowsAll.Should().BeFalse();
    }

    [Fact]
    public async Task DroppingOnePicture_WaitsForTheOther()
    {
        var folder = _bench.Folder("one", "x", "y");

        await Session.DropAsync(After, [Path.Combine(folder, "x.png")]);
        _bench.Stage.Should().Be("one/x > -");
        State.After.Should().BeNull();
        (State.CanAdd, State.ShowsAll).Should().Be((false, true));

        await Session.DropAsync(After, [Path.Combine(folder, "y.png")]);
        _bench.Pairs.Should().Be("x>y");
    }

    // Its partner is looked for on both sides. When the user takes one of them for something else, the dropped picture is what is left.
    [Theory]
    [InlineData(ComparerSide.After, 1)]
    [InlineData(ComparerSide.After, 2)]
    [InlineData(ComparerSide.Before, 1)]
    [InlineData(ComparerSide.Before, 2)]
    public async Task OnePictureDroppedOnASide_IsThatSide_WhenTheOtherIsChosenMeanwhile(ComparerSide side, int version)
    {
        _bench.Version("P", 1, "a").Version("P", 2, "a");
        var other = _bench.Folder("other", "a");
        await Session.ShowAsync();
        using var gate = new ManualResetEventSlim();
        Session.ReadFolder = folder =>
        {
            if (folder != other) gate.Wait(PatientWaits.Guard);
            return ComparerFolder.Read(folder);
        };

        var drop = Session.DropAsync(side, [_bench.Files.PathOf("P", $"V{version}", "a.png")]);
        await Session.ChooseFolderAsync(side == After ? Before : After, other);
        gate.Set();
        await drop;

        _bench.Stage.Should().Be(side == After ? $"other/a > P V{version}/a" : $"P V{version}/a > other/a");
    }

    [Fact]
    public async Task OnePictureDroppedOnASide_IsThatSide_AlsoWhenItsPartnerLiesBesideIt()
    {
        var (one, other) = (_bench.Folder("one", "x", "x_upscaled"), _bench.Folder("other", "x"));
        using var gate = new ManualResetEventSlim();
        Session.ReadFolder = folder =>
        {
            if (folder != other) gate.Wait(PatientWaits.Guard);
            return ComparerFolder.Read(folder);
        };

        var drop = Session.DropAsync(After, [Path.Combine(one, "x.png")]);
        await Session.ChooseFolderAsync(Before, other);
        gate.Set();
        await drop;

        (_bench.Stage, State.AfterPictures.Count).Should().Be(("other/x > one/x", 1));
    }

    [Fact]
    public async Task VideosDroppedBesideOnePicture_AreCounted()
    {
        var folder = _bench.Folder("one", "x");
        File.WriteAllText(Path.Combine(folder, "clip.mp4"), "video");

        await Session.DropAsync(Before, [Path.Combine(folder, "x.png"), Path.Combine(folder, "clip.mp4")]);

        (_bench.Stage, State.Videos).Should().Be(("one/x > -", 1));
    }

    [Fact]
    public async Task DroppingNoPicture_SaysSo()
    {
        var folder = _bench.Folder("one");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "x");

        await Session.DropAsync(Before, [Path.Combine(folder, "notes.txt")]);

        State.IsEmpty.Should().BeTrue();
        State.Notice.Should().Be("No pictures in what was dropped.");
    }

    // ---------- reading again ----------

    // Review Focus 1.
    [Fact]
    public async Task AReplacedPicture_IsShownInTheSamePair()
    {
        _bench.Version("P", 1, "a", "b").Version("P", 2, "a", "b");
        await Session.ChooseDatasetAsync(Before, "P");
        Session.Step(CompareStep.Next);
        var path = State.ShownAfter!.Media.Path;
        File.WriteAllBytes(path, DatasetFixture.Encode(8, 8, SkiaSharp.SKColors.Red, SkiaSharp.SKEncodedImageFormat.Png));
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc));

        await Session.RefreshAsync();

        _bench.Stage.Should().Be("P V1/b > P V2/b");
        State.ShownAfter!.Media.LastWriteUtc.Should().Be(new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc));
        State.Index.Should().Be(1);
    }

    [Fact]
    public async Task APairThatIsGone_MakesRoomForItsNeighbour()
    {
        _bench.Version("P", 1, "a", "b", "c").Version("P", 2, "a", "b", "c");
        await Session.ChooseDatasetAsync(Before, "P");
        Session.Step(CompareStep.Next);
        File.Delete(_bench.Files.PathOf("P", "V1", "b.png"));
        File.Delete(_bench.Files.PathOf("P", "V2", "b.png"));

        await Session.RefreshAsync();

        _bench.Stage.Should().Be("P V1/c > P V2/c");
    }

    // Review Focus 3.
    [Fact]
    public async Task AFolderThatIsGoneAtAReread_KeepsItsPictures_AndIsSaidOnce()
    {
        var folder = _bench.Folder("one", "x", "x_upscaled");
        await Session.ChooseFolderAsync(Before, folder);
        var away = folder + "-away";
        Directory.Move(folder, away);

        await Session.RefreshAsync();
        await Session.RefreshAsync();

        _bench.Pairs.Should().Be("x>x_upscaled");
        State.Problem.Should().Be("A folder cannot be read right now: its pictures are those of the last look.");
        _bench.Log.Line("*could not be read*").Detail.Should().Contain("one");

        Directory.Move(away, folder);
        await Session.RefreshAsync();
        State.Problem.Should().BeNull();
    }

    [Fact]
    public async Task ARereadThatFindsTheSame_ChangesAndSaysNothing()
    {
        await Session.ChooseFolderAsync(Before, _bench.Folder("one", "x", "x_upscaled", "y"));
        _bench.Log.Line("Image Comparer: 1 pair, 1 picture without a partner").Detail.Should().Contain("one");
        var (before, lines, changes) = (State, _bench.Log.Messages.Count(), 0);
        Session.Changed += () => changes++;

        await Session.RefreshAsync();

        State.Should().BeSameAs(before);
        changes.Should().Be(0);
        _bench.Log.Messages.Should().HaveCount(lines);
        _bench.Log.NoMessageHolds("one", "x_upscaled");
    }

    // ---------- the page's setting ----------

    [Fact]
    public async Task TheLayout_IsReadOnce_AndSaved()
    {
        _bench.Settings.Settings = _bench.Settings.Settings with { ComparerView = CompareLayout.SideBySide };
        await Session.ShowAsync();
        Session.Layout.Should().Be(CompareLayout.SideBySide);

        await Session.SetLayoutAsync(CompareLayout.Slider);

        _bench.Settings.SavedComparerViews.Should().Equal(CompareLayout.Slider);
        Session.Hide();
        _bench.Settings.Settings = _bench.Settings.Settings with { ComparerView = CompareLayout.SideBySide };
        await Session.ShowAsync();
        Session.Layout.Should().Be(CompareLayout.Slider);
    }

    [Fact]
    public async Task ALayoutThatCannotBeSaved_CountsAllTheSame()
    {
        _bench.Settings.SaveError = new IOException("The file is held.");

        await Session.SetLayoutAsync(CompareLayout.SideBySide);

        Session.Layout.Should().Be(CompareLayout.SideBySide);
        Session.LayoutProblem.Should().Be("The view could not be saved: The file is held.");
        _bench.Settings.SaveError = null;
        await Session.SetLayoutAsync(CompareLayout.Slider);
        Session.LayoutProblem.Should().BeNull();
    }

    [Fact]
    public async Task TheBar_IsReadOnce_AndSaved()
    {
        _bench.Settings.Settings = _bench.Settings.Settings with { ComparerBar = CompareBar.Hidden };
        var changes = 0;
        Session.Changed += () => changes++;
        await Session.ShowAsync();
        Session.Bar.Should().Be(CompareBar.Hidden);
        changes.Should().BePositive("the page was drawn with the bar");

        await Session.SetBarAsync(CompareBar.AutoHide);
        await Session.SetBarAsync(CompareBar.AutoHide);

        _bench.Settings.SavedComparerBars.Should().Equal(CompareBar.AutoHide);
        Session.Hide();
        _bench.Settings.Settings = _bench.Settings.Settings with { ComparerBar = CompareBar.Hidden };
        await Session.ShowAsync();
        Session.Bar.Should().Be(CompareBar.AutoHide);
    }

    // Each of the two is read for itself: a click while the settings are being read settles only what was clicked.
    [Fact]
    public async Task AChoiceBeforeTheSettingsAreRead_CountsForItselfOnly()
    {
        await Session.SetBarAsync(CompareBar.Hidden);
        _bench.Settings.Settings = _bench.Settings.Settings with { ComparerView = CompareLayout.SideBySide, ComparerBar = CompareBar.Shown };

        await Session.ShowAsync();

        (Session.Layout, Session.Bar).Should().Be((CompareLayout.SideBySide, CompareBar.Hidden));
    }

    [Fact]
    public async Task ABarThatCannotBeSaved_CountsAllTheSame()
    {
        _bench.Settings.SaveError = new IOException("The file is held.");

        await Session.SetBarAsync(CompareBar.AutoHide);

        Session.Bar.Should().Be(CompareBar.AutoHide);
        Session.LayoutProblem.Should().Be("The view could not be saved: The file is held.");
    }

    // They are two settings: one that was saved says nothing about the other.
    [Fact]
    public async Task WhatCouldNotBeSaved_IsSaidUntilItIs()
    {
        _bench.Settings.SaveError = new IOException("The file is held.");
        await Session.SetLayoutAsync(CompareLayout.SideBySide);
        _bench.Settings.SaveError = null;

        await Session.SetBarAsync(CompareBar.AutoHide);

        Session.LayoutProblem.Should().Be("The view could not be saved: The file is held.", "the layout is still not saved");
        await Session.SetLayoutAsync(CompareLayout.Slider);
        Session.LayoutProblem.Should().BeNull();
    }
}
