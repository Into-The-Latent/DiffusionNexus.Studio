using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Comparing;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Comparing;

/// <summary>What the Image Comparer shows in SFW mode (#113): a pair is judged as one, by the rules the datasets and the Gallery have.</summary>
public sealed class ComparerSessionSfwTests : IDisposable
{
    private readonly ComparerBench _bench = new(ContentMode.Sfw);

    private ComparerSession Session => _bench.Session;

    private ComparerState State => _bench.State;

    private static ComparerSide Before => ComparerSide.Before;

    private static ComparerSide After => ComparerSide.After;

    public void Dispose() => _bench.Dispose();

    /// <summary>The page is there, and the library has answered.</summary>
    private async Task ShowAsync()
    {
        await Session.ShowAsync();
        await Known();
    }

    private Task Known() => Wait.Until(() => State.Knowledge.IsKnown, "the library's answer");

    private async Task<string> SafeFolderAsync(string name, params string[] names)
    {
        var folder = _bench.Folder(name, names);
        foreach (var file in Directory.GetFiles(folder)) _bench.Marks.Mark(file, isNsfw: false);
        await ShowAsync();
        return folder;
    }

    // ---------- datasets ----------

    [Fact]
    public async Task ADatasetsPictures_FollowTheirVersion_AndNeedNoLibrary()
    {
        _bench.Database.Status = DatabaseStatus.Unavailable;
        _bench.Version("P", 1, "a").Version("P", 2, "a");

        await Session.ShowAsync();
        await Session.ChooseDatasetAsync(Before, "P");

        _bench.Pairs.Should().Be("a>a");
        State.Pairs[0].IsBlurred.Should().BeFalse();
        (State.HiddenPairs, State.NotAnswered, State.BlurredPairs).Should().Be((0, 0, 0));
        _bench.Marks.Reads.Should().Be(0);
    }

    [Fact]
    public async Task HiddenVersions_AreNeverTheFirstChoice()
    {
        _bench.Version("P", 1, "a").Version("P", 2, "a").Version("P", 3, "a").Version("P", 4, "a");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "2": true, "4": true }, "VersionBranchedFrom": { "3": 2 } }""");

        await Session.ChooseDatasetAsync(Before, "P");

        State.Before!.Source.Should().Be(new DatasetSource("P", 1));
        State.After!.Source.Should().Be(new DatasetSource("P", 3));
    }

    // Review Focus 2.
    [Fact]
    public async Task SwitchingToSfw_HidesAnNsfwVersion_AndTheWayBackShowsTheSamePair()
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        _bench.Version("P", 1, "a", "b", "lonely").Version("P", 2, "a", "b");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "2": true } }""");
        await Session.ShowAsync();
        await Session.ChooseDatasetAsync(Before, "P");
        Session.Step(CompareStep.Next);

        await _bench.Mode.SetModeAsync(ContentMode.Sfw);

        State.Pairs.Should().BeEmpty();
        State.HiddenPairs.Should().Be(2);
        _bench.Stage.Should().Be("- > -");
        State.After!.IsHidden.Should().BeTrue();
        State.Before!.IsHidden.Should().BeFalse();
        // What is only in hidden pairs shows the same subject.
        _bench.BeforeRow.Should().Be("lonely?");
        _bench.AfterRow.Should().BeEmpty();
        State.ShowsAll.Should().BeFalse();

        await _bench.Mode.SetModeAsync(ContentMode.Nsfw);
        _bench.Stage.Should().Be("P V1/b > P V2/b");
        State.Index.Should().Be(1);
    }

    [Fact]
    public async Task TheFolderOfAnNsfwVersion_IsNsfw_HoweverItGotHere()
    {
        _bench.Version("P", 1, "a", "a_upscaled", "b");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "1": true } }""");
        var folder = _bench.Files.PathOf("P", "V1");
        foreach (var file in Directory.GetFiles(folder)) _bench.Marks.Mark(file, isNsfw: false);
        await ShowOnce();

        await Session.ChooseFolderAsync(Before, folder);

        State.Pairs.Should().BeEmpty();
        (State.HiddenPairs, State.HiddenPictures).Should().Be((1, 1));
        State.Before!.IsHidden.Should().BeTrue();
        _bench.Stage.Should().Be("- > -");
    }

    private Task ShowOnce() => Session.ShowAsync();

    [Fact]
    public async Task AVersionThatIsMarkedMeanwhile_IsHidden()
    {
        _bench.Version("P", 1, "a").Version("P", 2, "a");
        await Session.ShowAsync();
        await Session.ChooseDatasetAsync(Before, "P");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "1": true } }""");

        await _bench.Datasets.RefreshAsync();

        await Wait.Until(() => State.HiddenPairs == 1, "the list's change");
        State.Pairs.Should().BeEmpty();
    }

    // ---------- everything else: the Gallery's rule ----------

    [Fact]
    public async Task APair_IsHiddenWhenOneIsNsfw_ByMarkOrRating()
    {
        var folder = await SafeFolderAsync("one", "a", "a_upscaled", "b", "b_upscaled", "c", "c_upscaled");
        _bench.Marks.Mark(Path.Combine(folder, "a_upscaled.png"), isNsfw: true);
        await _bench.Marks.SetMarkAsync([Path.Combine(folder, "b.png")], null);
        _bench.Marks.Rate(Path.Combine(folder, "b.png"), "explicit");
        _bench.Marks.RaiseChanged();

        await Session.ChooseFolderAsync(Before, folder);
        await Wait.Until(() => State.HiddenPairs == 2, "the marks");

        _bench.Pairs.Should().Be("c>c_upscaled");
        _bench.Stage.Should().Be("one/c > one/c_upscaled");
        _bench.BeforeRow.Should().Be("c, c_upscaled");
        State.HiddenPictures.Should().Be(0);
    }

    [Fact]
    public async Task APair_IsBlurredWhenOneIsNotChecked_UntilTheUserWantsToSeeIt()
    {
        var folder = await SafeFolderAsync("one", "a", "b", "b_upscaled", "c", "c_upscaled");
        await _bench.Marks.SetMarkAsync([Path.Combine(folder, "a.png"), Path.Combine(folder, "b.png"), Path.Combine(folder, "c_upscaled.png")], null);

        await Session.ChooseFolderAsync(Before, folder);
        await Wait.Until(() => State.BlurredPairs == 2, "the marks");

        State.BlurredPictures.Should().Be(1);
        State.ShownBefore!.IsBlurred.Should().BeTrue();
        State.ShownAfter!.IsBlurred.Should().BeTrue();
        State.BeforePictures.Should().OnlyContain(p => p.IsBlurred);

        Session.Unblur();
        State.ShownBefore!.IsBlurred.Should().BeFalse();
        State.ShownAfter!.IsBlurred.Should().BeFalse();
        (State.BlurredPairs, State.BlurredPictures).Should().Be((1, 1));

        Session.UnblurAll();
        (State.BlurredPairs, State.BlurredPictures).Should().Be((0, 0));
        await _bench.Mode.SetModeAsync(ContentMode.Nsfw);
        await _bench.Mode.SetModeAsync(ContentMode.Sfw);
        State.BlurredPairs.Should().Be(0);
    }

    // Review Focus 1, the second half.
    [Fact]
    public async Task AnUnblurredPictureThatIsReplaced_IsBlurredAgain()
    {
        await Session.ShowAsync();
        var folder = _bench.Folder("one", "a", "a_upscaled");
        await Session.ChooseFolderAsync(Before, folder);
        await Known();
        Session.UnblurAll();
        State.Pairs[0].IsBlurred.Should().BeFalse();

        File.SetLastWriteTimeUtc(Path.Combine(folder, "a_upscaled.png"), new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc));
        await Session.RefreshAsync();

        State.Pairs[0].IsBlurred.Should().BeTrue();
    }

    [Fact]
    public async Task ByHand_TwoPicturesAreJudgedAsOne()
    {
        var folder = await SafeFolderAsync("one", "a", "b");
        await _bench.Marks.SetMarkAsync([Path.Combine(folder, "b.png")], null);

        await Session.ChooseFolderAsync(Before, folder);
        await Wait.Until(() => State.BlurredPictures == 1, "the marks");

        _bench.Stage.Should().Be("one/a > one/b");
        State.ShownBefore!.IsBlurred.Should().BeTrue();
        State.ShownAfter!.IsBlurred.Should().BeTrue();
        Session.Unblur();
        State.ShownBefore!.IsBlurred.Should().BeFalse();
    }

    [Fact]
    public async Task WhileTheLibraryOpens_NothingThatNeedsItIsShown()
    {
        _bench.Database.Status = DatabaseStatus.Opening;
        await Session.ShowAsync();
        await Session.ChooseFolderAsync(Before, _bench.Folder("one", "a", "a_upscaled", "b"));

        State.Pairs.Should().BeEmpty();
        State.NotAnswered.Should().Be(2);
        State.Knowledge.Status.Should().Be(GalleryKnowledgeStatus.Opening);
        _bench.Stage.Should().Be("- > -");
        _bench.BeforeRow.Should().BeEmpty();

        _bench.Database.SetStatus(DatabaseStatus.Ready);
        await Known();
        _bench.Pairs.Should().Be("a>a_upscaled");
        State.NotAnswered.Should().Be(0);
    }

    [Fact]
    public async Task AMarkThatWasMadeWhileThePageWasAway_CountsAtOnce()
    {
        var folder = await SafeFolderAsync("one", "a", "a_upscaled");
        await Session.ChooseFolderAsync(Before, folder);
        await Wait.Until(() => State.Pairs.Count == 1, "the marks");

        Session.Hide();
        await _bench.Marks.SetMarkAsync([Path.Combine(folder, "a.png")], true);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _bench.Marks.ReadGate = gate.Task;
        var back = Session.ShowAsync();

        State.Pairs.Should().BeEmpty();
        gate.SetResult();
        await back;
        await Wait.Until(() => State.HiddenPairs == 1, "the mark");
    }

    [Fact]
    public async Task InNsfwMode_NothingIsHiddenOrBlurred_AndASwitchNeedsNoWait()
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        var folder = _bench.Folder("one", "a", "a_upscaled", "b", "b_upscaled");
        _bench.Marks.Mark(Path.Combine(folder, "a.png"), isNsfw: true);
        await Session.ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        State.Pairs.Should().HaveCount(2).And.OnlyContain(p => !p.IsBlurred);
        await Known();

        _bench.Mode.Mode = ContentMode.Sfw;

        _bench.Pairs.Should().Be("b>b_upscaled");
        (State.HiddenPairs, State.BlurredPairs).Should().Be((1, 1));
    }

    // Its pictures stay as those of the last look, but nobody lists its mark any more.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnNsfwDatasetThatIsGoneWhileOpen_StaysHidden(bool isDeleted)
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        _bench.Version("Keep", 1, "k").Version("Secret", 1, "nude").Version("Secret", 2, "nude");
        _bench.Files.Settings("Secret", """{ "VersionNsfwFlags": { "1": true, "2": true } }""");
        await ShowAsync();
        await Session.ChooseDatasetAsync(Before, "Secret");

        if (isDeleted) Directory.Delete(_bench.Files.PathOf("Secret"), recursive: true);
        else Directory.Move(_bench.Files.PathOf("Secret"), _bench.Files.PathOf("Other"));
        await Session.RefreshAsync();
        await Session.RefreshAsync();
        _bench.Stage.Should().Be("V1/nude > V2/nude", "in NSFW mode the last look is still shown");

        await _bench.Mode.SetModeAsync(ContentMode.Sfw);
        (_bench.Stage, State.HiddenPairs, State.BlurredPairs).Should().Be(("- > -", 1, 0));
        (State.Before!.IsHidden, State.After!.IsHidden).Should().Be((true, true));
    }

    [Fact]
    public async Task AVersionWhoseMarkWasTakenAway_IsShown()
    {
        _bench.Version("P", 1, "a").Version("P", 2, "a");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "2": true } }""");
        _bench.Mode.Mode = ContentMode.Nsfw;
        await ShowAsync();
        await Session.ChooseDatasetAsync(Before, "P");
        await _bench.Mode.SetModeAsync(ContentMode.Sfw);
        State.HiddenPairs.Should().Be(1);

        _bench.Files.Settings("P", "{ }");
        await Session.RefreshAsync();

        (_bench.Stage, State.HiddenPairs).Should().Be(("P V1/a > P V2/a", 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHiddenPair_IsBackWithNsfwMode_AlsoAfterALookAndASwap(bool isSwapped)
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        var folder = _bench.Folder("one", "a", "a_upscaled", "b", "b_upscaled", "c", "c_upscaled");
        foreach (var file in Directory.GetFiles(folder)) _bench.Marks.Mark(file, isNsfw: Path.GetFileName(file)[0] == 'b');
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        Session.Step(CompareStep.Next);
        _bench.Stage.Should().Be("one/b > one/b_upscaled");

        await _bench.Mode.SetModeAsync(ContentMode.Sfw);
        _bench.Stage.Should().Be("one/c > one/c_upscaled");
        ComparerBench.Picture(Path.Combine(folder, "d.png"));
        await Session.RefreshAsync();
        _bench.Stage.Should().Be("one/c > one/c_upscaled");
        if (isSwapped) Session.Swap();

        await _bench.Mode.SetModeAsync(ContentMode.Nsfw);
        _bench.Stage.Should().Be(isSwapped ? "one/b_upscaled > one/b" : "one/b > one/b_upscaled");
    }

    // The way back is to what the user was at last: a step in SFW mode counts.
    [Fact]
    public async Task AStepInSfwMode_IsWhatTheWayBackShows()
    {
        var folder = _bench.Folder("one", "a", "a_upscaled", "b", "b_upscaled", "c", "c_upscaled");
        foreach (var file in Directory.GetFiles(folder)) _bench.Marks.Mark(file, isNsfw: Path.GetFileName(file)[0] == 'a');
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        Session.Step(CompareStep.Next);
        ComparerBench.Picture(Path.Combine(folder, "d.png"));
        await Session.RefreshAsync();

        await _bench.Mode.SetModeAsync(ContentMode.Nsfw);

        _bench.Stage.Should().Be("one/c > one/c_upscaled");
    }

    [Fact]
    public async Task TwoByHandThatAreHidden_AreBackWithNsfwMode_AlsoAfterALookAndASwap()
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        var folder = Marked("one", isNsfw: n => n == "m", "a", "a_upscaled", "m", "n");
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        Session.Pick(Before, State.BeforePictures.Single(p => p.Media.Name == "m.png"));
        Session.Pick(After, State.AfterPictures.Single(p => p.Media.Name == "n.png"));

        await _bench.Mode.SetModeAsync(ContentMode.Sfw);
        _bench.Stage.Should().Be("one/a > one/a_upscaled");
        ComparerBench.Picture(Path.Combine(folder, "o.png"));
        await Session.RefreshAsync();
        Session.Swap();

        await _bench.Mode.SetModeAsync(ContentMode.Nsfw);
        _bench.Stage.Should().Be("one/n > one/m");
    }

    // What the user sees stays, although it is only the neighbour of what he is at.
    [Theory]
    [InlineData("b", "b_x")]
    [InlineData("d", "e")]
    public async Task ALookInSfwMode_KeepsWhatTheUserSees(string hidden, string arrives)
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        string[] names = ["a", hidden, "c"];
        var folder = Marked("one", isNsfw: n => n[0] == hidden[0], [.. names.SelectMany(n => (string[])[n, n + "_upscaled"])]);
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        Session.Open(State.Pairs.Single(p => p.Before.Media.Name == hidden + ".png"));
        await _bench.Mode.SetModeAsync(ContentMode.Sfw);
        _bench.Stage.Should().Be("one/c > one/c_upscaled");

        foreach (var name in (string[])[arrives, arrives + "_upscaled"]) _bench.Marks.Mark(ComparerBench.Picture(Path.Combine(folder, name + ".png")), isNsfw: false);
        await Session.RefreshAsync();
        await Known();
        (_bench.Stage, State.Pairs.Count).Should().Be(("one/c > one/c_upscaled", 3));

        // The hidden one goes: he stays where he is.
        File.Delete(Path.Combine(folder, hidden + ".png"));
        await Session.RefreshAsync();
        _bench.Stage.Should().Be("one/c > one/c_upscaled");
        await _bench.Mode.SetModeAsync(ContentMode.Nsfw);
        _bench.Stage.Should().Be("one/c > one/c_upscaled");
    }

    [Fact]
    public async Task ASwapInSfwMode_KeepsWhatTheUserSees()
    {
        var folder = Marked("one", isNsfw: n => n[0] == 'a', "a", "a_upscaled", "c", "c_upscaled");
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        foreach (var name in (string[])["b", "b_upscaled"]) ComparerBench.Picture(Path.Combine(folder, name + ".png"));
        await Session.RefreshAsync();

        Session.Swap();

        _bench.Stage.Should().Be("one/c_upscaled > one/c");
    }

    [Fact]
    public async Task ALookInSfwMode_KeepsWhatTheUserSees_AlsoWhenTheFirstPairWasNeverShown()
    {
        var folder = Marked("one", isNsfw: n => n[0] == 'a', "a", "a_upscaled", "c", "c_upscaled");
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        _bench.Stage.Should().Be("one/c > one/c_upscaled");

        foreach (var name in (string[])["b", "b_upscaled"]) ComparerBench.Picture(Path.Combine(folder, name + ".png"));
        await Session.RefreshAsync();

        (_bench.Stage, State.Pairs.Count).Should().Be(("one/c > one/c_upscaled", 2));
    }

    // Nothing is on the stage, and the page says "Choose from the pictures below": what is clicked is shown.
    [Fact]
    public async Task WhileEveryPairIsHidden_APictureThatIsPicked_IsShown()
    {
        var folder = Marked("one", isNsfw: n => n[0] == 'a', "a", "a_upscaled", "m", "n");
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, folder);
        Session.ShowAllPictures(true);
        _bench.Stage.Should().Be("- > -");

        Session.Pick(After, State.AfterPictures.Single(p => p.Media.Name == "m.png"));
        _bench.Stage.Should().Be("- > one/m");
        Session.Pick(Before, State.BeforePictures.Single(p => p.Media.Name == "n.png"));
        (_bench.Stage, State.CanAdd).Should().Be(("one/n > one/m", true));
    }

    [Fact]
    public async Task WhileAWholeSideIsHidden_APictureThatIsPicked_IsShown()
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        _bench.Version("P", 1, "a", "l1", "l2").Version("P", 2, "a");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "2": true } }""");
        await ShowAsync();
        await Session.ChooseDatasetAsync(Before, "P");
        await _bench.Mode.SetModeAsync(ContentMode.Sfw);

        foreach (var name in (string[])["l1", "l2"])
        {
            Session.Pick(Before, State.BeforePictures.Single(p => p.Media.Name == name + ".png"));
            _bench.Stage.Should().Be($"P V1/{name} > -");
        }
    }

    // Its pictures lie in its own folder; the old app moves them into V1 while they are open, and their folder is no version any more.
    [Fact]
    public async Task TheOwnFolderOfAnNsfwDataset_IsNsfw_AlsoWhenItIsNoVersion()
    {
        Flat("Old");
        await ShowAsync();
        await Session.DropAsync(Before, [_bench.Files.PathOf("Old", "nude.png"), _bench.Files.PathOf("Old", "nude_upscaled.png")]);
        (State.HiddenPairs, State.BlurredPairs).Should().Be((1, 0));

        MoveIntoV1("Old");
        await Session.RefreshAsync();
        (_bench.Stage, State.HiddenPairs, State.BlurredPairs).Should().Be(("- > -", 1, 0));

        Directory.Move(_bench.Files.PathOf("Old"), _bench.Files.PathOf("New"));
        await Session.RefreshAsync();
        (_bench.Stage, State.HiddenPairs, State.BlurredPairs).Should().Be(("- > -", 1, 0));
    }

    [Fact]
    public async Task TheOwnFolderOfAnNsfwDataset_IsNotNamed_AlsoWhenItIsRenamed()
    {
        _bench.Version("P", 1, "v");
        foreach (var name in (string[])["loose", "loose_upscaled"]) _bench.Files.Picture(Path.Combine("P", name + ".png"));
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "1": true } }""");
        await ShowAsync();
        await Session.ChooseFolderAsync(Before, _bench.Files.PathOf("P"));
        (State.Before!.IsHidden, State.HiddenPairs).Should().Be((true, 1));

        Directory.Move(_bench.Files.PathOf("P"), _bench.Files.PathOf("Q"));
        await Session.RefreshAsync();

        (State.Before!.IsHidden, State.HiddenPairs, State.BlurredPairs).Should().Be((true, 1, 0));
    }

    // What its folder was before says nothing about the version that lies in it now.
    [Fact]
    public async Task ADatasetThatGotVersions_AndIsNotNsfwAnyMore_IsShown()
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        Flat("Old");
        await ShowAsync();
        await Session.ChooseDatasetAsync(Before, "Old");

        MoveIntoV1("Old");
        _bench.Files.Settings("Old", "{ }");
        await Session.RefreshAsync();
        await _bench.Mode.SetModeAsync(ContentMode.Sfw);

        (_bench.Stage, State.HiddenPairs).Should().Be(("Old V1/nude > Old V1/nude_upscaled", 0));
    }

    /// <summary>An NSFW dataset of the old app that has no version folders.</summary>
    private void Flat(string dataset)
    {
        foreach (var name in (string[])["nude", "nude_upscaled"]) _bench.Files.Picture(Path.Combine(dataset, name + ".png"));
        _bench.Files.Settings(dataset, """{ "IsNsfw": true, "VersionNsfwFlags": { "1": true } }""");
    }

    private void MoveIntoV1(string dataset)
    {
        Directory.CreateDirectory(_bench.Files.PathOf(dataset, "V1"));
        foreach (var name in (string[])["nude.png", "nude_upscaled.png"]) File.Move(_bench.Files.PathOf(dataset, name), _bench.Files.PathOf(dataset, "V1", name));
    }

    private string Marked(string name, Func<string, bool> isNsfw, params string[] names)
    {
        var folder = _bench.Folder(name, names);
        foreach (var file in Directory.GetFiles(folder)) _bench.Marks.Mark(file, isNsfw(Path.GetFileNameWithoutExtension(file)));
        return folder;
    }

    [Fact]
    public async Task WhenOnlyThePairsAreHidden_TheStageLeadsToTheOthers()
    {
        _bench.Mode.Mode = ContentMode.Nsfw;
        _bench.Version("P", 1, "a", "l1", "l2").Version("P", 2, "a");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "2": true } }""");
        await ShowAsync();
        await Session.ChooseDatasetAsync(Before, "P");
        await _bench.Mode.SetModeAsync(ContentMode.Sfw);
        (State.Pictures, State.HiddenPairs).Should().Be((2, 1));

        ComparerWords.MissingText(State, CompareBar.Shown).Should().Be("SFW mode hides all of these pairs. The other pictures are under \"All pictures\".");
        ComparerWords.MissingText(State, CompareBar.Hidden).Should().Be("SFW mode hides all of these pairs. The other pictures are under \"All pictures\".");
        Session.ShowAllPictures(true);
        ComparerWords.MissingText(State, CompareBar.Shown).Should().Be("SFW mode hides all of these pairs. Choose from the pictures below.");
        ComparerWords.MissingText(State, CompareBar.Hidden).Should().Be("SFW mode hides all of these pairs. The other pictures are under \"Show bar\".");
        ComparerWords.MissingText(State, CompareBar.AutoHide).Should().Be("SFW mode hides all of these pairs. The other pictures are in the bar at the lower edge.");

        Session.Pick(Before, State.BeforePictures[0]);
        ComparerWords.MissingText(State, CompareBar.Shown).Should().Be("Choose the other picture in the row below.");
        ComparerWords.MissingText(State, CompareBar.Hidden).Should().Be("Choose the other picture under \"Show bar\".");
        ComparerWords.MissingText(State, CompareBar.AutoHide).Should().Be("Choose the other picture in the bar at the lower edge.");
    }

    [Fact]
    public async Task Hide_LetsGoOfEverything()
    {
        await Session.ShowAsync();
        _bench.Marks.Listeners.Should().Be(1);

        Session.Hide();

        _bench.Marks.Listeners.Should().Be(0);
        _bench.Database.ChangedSubscribers.Should().Be(0);
    }
}
