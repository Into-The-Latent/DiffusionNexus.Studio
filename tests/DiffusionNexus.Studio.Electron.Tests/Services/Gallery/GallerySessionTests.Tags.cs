using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>The filter by tags in the session (#83): what is shown, what each tag's number is, and what SFW mode may name.</summary>
public sealed partial class GallerySessionTests
{
    /// <summary>
    /// Seven files, newest first. Two safe ones with tags, two NSFW ones with tags ("nude" is only theirs), a checked one without any, a picture
    /// nobody checked and a video.
    /// </summary>
    private void TaggedFiles()
    {
        _marks.RateWith(_fixture.Picture("sea.png", minutes: 7), "general", "beach", "long_hair", "smile");
        _marks.RateWith(_fixture.Picture("hill.png", minutes: 6), "sensitive", "long_hair", "smile");
        _marks.RateWith(_fixture.Picture("night.png", minutes: 5), "explicit", "long_hair", "nude", "smile");
        _marks.RateWith(_fixture.Picture("bare.png", minutes: 4), "explicit", "nude");
        _marks.RateWith(_fixture.Picture("plain.png", minutes: 3), "general");
        _fixture.Picture("new.png", minutes: 2);
        _fixture.Video("clip.mp4", minutes: 1);
    }

    /// <summary>The session with the panel open and the tags read.</summary>
    private async Task WithTagsAsync(ContentMode mode = ContentMode.Nsfw)
    {
        TaggedFiles();
        _mode.Mode = mode;
        await StartedAsync();
        await _session.ShowTagsAsync(true);
        await Wait.Until(() => _session.View!.Tags.Status == GalleryTagsStatus.Known, "the tags");
    }

    private GalleryTagsView Tags => _session.View!.Tags;

    /// <summary>The panel's rows in their order: "long_hair 3", a ticked one "* long_hair 3".</summary>
    private IEnumerable<string>? Rows => Tags.List?.Select(t => $"{(t.IsTicked ? "* " : "")}{t.Name} {t.Count}");

    private async Task Tick(params string[] tags)
    {
        foreach (var tag in tags) await _session.TickAsync(tag, true);
    }

    private void SaveOver(string title) => File.WriteAllText(Path.Combine(_fixture.Root, title), "another picture");

    // ---------- a rating of the first frame alone (#101) ----------

    // Tags of a rating that does not count would be those of a frame nobody may rely on.
    [Fact]
    public async Task TagsCount_WhereTheRatingCounts_AndComeWithWhatTheLookFinds()
    {
        TaggedFiles();
        var (sea, hill, night) = (Path.Combine(_fixture.Root, "sea.png"), Path.Combine(_fixture.Root, "hill.png"), Path.Combine(_fixture.Root, "night.png"));
        _marks.Rate(sea, "general", isStill: null);
        _marks.Rate(hill, "sensitive", isStill: false);
        _marks.Rate(night, "explicit", isStill: null);
        await StartedAsync();
        await _session.ShowTagsAsync(true);
        await Wait.Until(() => _session.View!.Tags.Status == GalleryTagsStatus.Known, "the tags");

        Rows.Should().Equal("nude 2", "long_hair 1", "smile 1");
        await Tick("long_hair");
        Shown.Should().Equal("night.png");

        var file = Item("sea.png").File.Media;
        var reads = _marks.AllTagsReads.Length;
        await _marks.SetStillAsync([new StillFound(sea, file.Length, file.LastWriteUtc, true)]);
        await Wait.Until(() => Shown.Count() == 2, "the picture that is still");
        Shown.Should().Equal("sea.png", "night.png");
        Rows.Should().Equal("* long_hair 2", "smile 2", "beach 1", "nude 1");

        // The rating has kept its number: there is nothing new to read.
        await Wait.Until(() => _marks.AllTagsReads.Length > reads, "the index' look at what is new");
        _marks.AllTagsReads[^1].Should().Be(_marks.AllTagsReads.Max()).And.BeGreaterThan(0);
        (await _marks.GetTagsAfterAsync(_marks.AllTagsReads[^1])).Files.Should().BeEmpty();
    }

    // ---------- the filter ----------

    [Fact]
    public async Task SeveralTags_ShowTheFilesThatCarryEveryOne()
    {
        await WithTagsAsync();
        Rows.Should().Equal("long_hair 3", "smile 3", "nude 2", "beach 1");

        await Tick("long_hair");
        Shown.Should().Equal("sea.png", "hill.png", "night.png");
        Rows.Should().Equal("* long_hair 3", "smile 3", "beach 1", "nude 1");
        _session.View!.Filtered.Should().Be(new GalleryFiltered(0, 0, 0, 0, 4, 0));

        await Tick("nude");
        Shown.Should().Equal("night.png");
        Rows.Should().Equal("* long_hair 1", "* nude 1", "smile 1");

        await Tick("beach");
        Shown.Should().BeEmpty();
        Rows.Should().Equal(["* long_hair 0", "* nude 0", "* beach 0"], "each can be unticked, and no other tag is left");

        await _session.TickAsync("nude", false);
        Shown.Should().Equal("sea.png");
        Tags.Named.Should().Equal("long_hair", "beach");
        await _session.ClearTagsAsync();
        Shown.Should().HaveCount(7);
        (_session.View!.Filtered, _session.Ticked).Should().Be((default(GalleryFiltered), GalleryTagChoice.None));
    }

    // Decision 6 in one sentence: the number beside a tag is how many files are left after ticking it.
    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task ATagsNumber_IsWhatIsLeftAfterTickingIt_WhateverElseIsChosen(ContentMode mode)
    {
        await WithTagsAsync(mode);
        foreach (var search in new[] { "", "i", "sea", "zebra" })
        foreach (var ticked in new string[][] { [], ["smile"], ["smile", "beach"] })
        {
            await _session.SearchAsync(search);
            await Tick(ticked);
            foreach (var row in Tags.List!.Where(t => !t.IsTicked).ToList())
            {
                await Tick(row.Name);
                Shown.Should().HaveCount(row.Count, $"{row.Name} with \"{search}\" and {ticked.Length} others");
                await _session.TickAsync(row.Name, false);
            }

            Tags.List!.Where(t => t.IsTicked).All(t => t.Count == Shown.Count()).Should().BeTrue();
            await _session.ClearTagsAsync();
        }
    }

    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task WithTickedTags_TheNumbersAddUp_WhateverIsChosen(ContentMode mode)
    {
        await WithTagsAsync(mode);
        await _session.FavoriteAsync([Item("sea.png"), Item("night.png")], true);
        var (hidden, all) = (mode == ContentMode.Sfw ? 2 : 0, 7);

        foreach (var kinds in Enum.GetValues<GalleryKinds>())
        foreach (var favorites in new[] { true, false })
        foreach (var search in new[] { "", "i", "zebra" })
        foreach (var ticked in new string[][] { [], ["smile"], ["long_hair", "nude"], ["no_such_tag"] })
        {
            await _session.ChooseAsync(Default with { Kinds = kinds, FavoritesOnly = favorites });
            await _session.SearchAsync(search);
            await _session.ClearTagsAsync();
            await Tick(ticked);

            var view = _session.View!;
            (view.HiddenBySfw + view.Filtered.Total + view.Shown.Count, view.HiddenBySfw).Should().Be((all, hidden));
            if (ticked.Length == 0) view.Filtered.WithoutTheTags.Should().Be(0);
            view.Shown.All(i => ticked.All(t => _marks.Tags.TryGetValue(i.Key, out var tags) && tags.Any(tag => tag.Name == t))).Should().BeTrue();
        }
    }

    // The search's own note counts "shown and hidden by the search" as all files, which is true only of the last filter.
    [Fact]
    public async Task TheTags_ComeBeforeTheSearch_AndAfterTheRest()
    {
        await WithTagsAsync();
        await _session.ChooseAsync(Default with { Kinds = GalleryKinds.Pictures });
        await _session.SearchAsync("hill");
        await Tick("long_hair");

        _session.View!.Filtered.Should().Be(new GalleryFiltered(0, 1, 0, 0, 3, 2));
        Shown.Should().Equal("hill.png");
    }

    [Fact]
    public async Task EqualNumbers_AreInTheOrderOfTheirNames_WhateverTheirCase()
    {
        _marks.RateWith(_fixture.Picture("a.png"), "general", "Zebra", "apple", "Banana", "cat_ears", "banana");
        _marks.RateWith(_fixture.Picture("b.png"), "general", "Zebra");
        await StartedAsync();
        await _session.ShowTagsAsync(true);
        await Wait.Until(() => Tags.Status == GalleryTagsStatus.Known, "the tags");

        Rows.Should().Equal("Zebra 2", "apple 1", "Banana 1", "banana 1", "cat_ears 1");
    }

    // ---------- whose tags count ----------

    // The library's rows stay when a file is saved over: its rating is not the file's any more, and neither are its tags.
    [Fact]
    public async Task TheTagsOfAFileThatIsAnotherOneByNow_DoNotCount()
    {
        await WithTagsAsync();
        await Tick("long_hair");
        SaveOver("sea.png");

        await _session.RefreshAsync();

        Shown.Should().Equal("hill.png", "night.png");
        Rows.Should().Equal("* long_hair 2", "smile 2", "nude 1");
        _index.Current.Files[Path.Combine(_fixture.Root, "sea.png")].TagIds.Should().HaveCount(3, "the index still holds what was read");

        _marks.RateWith(Path.Combine(_fixture.Root, "sea.png"), "general", "long_hair", "fox");
        _marks.RaiseChanged();
        await Wait.Until(() => Shown.Count() == 3 && Tags.List!.Any(t => t.Name == "fox"), "its new rating and tags");
        Rows.Should().Equal("* long_hair 3", "smile 2", "fox 1", "nude 1");
    }

    // Review round 1: a picture that was explicit is saved over and checked again. The session has the new rating, and the index still holds the old
    // one's tags: SFW mode named them, and counted them for the new picture.
    [Theory]
    [InlineData(ContentMode.Sfw)]
    [InlineData(ContentMode.Nsfw)]
    public async Task UntilTheIndexHasTheNewRating_TheOldOnesTagsDoNotCount(ContentMode mode)
    {
        await WithTagsAsync(mode);
        var night = Path.Combine(_fixture.Root, "night.png");
        var gate = Gate();
        _marks.AllTagsGate = gate.Task;
        SaveOver("night.png");
        await _session.RefreshAsync();
        _marks.RateWith(night, "general", "cat", "smile");
        _marks.RaiseChanged();
        await Wait.Until(() => Item("night.png").Check is { RatingLabel: "general" } && _marks.AllTagsReads.Length == 2, "the new rating, and the read that waits");

        // "nude" was on this picture and on one SFW mode hides.
        string[] others = mode == ContentMode.Sfw ? ["long_hair 2", "smile 2", "beach 1"] : ["long_hair 2", "smile 2", "beach 1", "nude 1"];
        await Wait.Until(() => Shown.Contains("night.png"), "the picture");
        Rows.Should().Equal(others);
        await Tick("nude");
        Shown.Should().Equal(mode == ContentMode.Sfw ? [] : ["bare.png"]);
        Tags.Unnamed.Should().HaveCount(mode == ContentMode.Sfw ? 1 : 0);
        await _session.ClearTagsAsync();
        await Tick("long_hair");
        Shown.Should().Equal("sea.png", "hill.png");
        await _session.ClearTagsAsync();

        gate.SetResult();
        await Wait.Until(() => Rows!.Contains("cat 1"), "the new tags");
        Rows.Should().Contain("smile 3").And.Contain("long_hair 2");
        await Tick("smile");
        Shown.Should().Equal("sea.png", "hill.png", "night.png");
    }

    [Fact]
    public async Task ARatingThatWentAway_TakesItsTagsWithIt()
    {
        await WithTagsAsync();
        _marks.Unrate(Path.Combine(_fixture.Root, "bare.png"));
        _marks.RaiseChanged();

        await Wait.Until(() => Rows!.Contains("nude 1"), "that it is gone");
        _index.Current.Files[Path.Combine(_fixture.Root, "bare.png")].TagIds.Should().ContainSingle("the index still holds what was read");
    }

    // The tagger looks at a picture again and says the same rating: nothing about the file's verdict is news, its tags are.
    [Fact]
    public async Task NewTags_WithTheSameRating_ChangeTheNumbers_AndTheFilter()
    {
        await WithTagsAsync();
        await Tick("smile");
        Shown.Should().Equal("sea.png", "hill.png", "night.png");

        _marks.RateWith(Path.Combine(_fixture.Root, "plain.png"), "general", "smile", "cat");
        _marks.RateWith(Path.Combine(_fixture.Root, "hill.png"), "sensitive", "cat");
        _marks.RaiseChanged();

        await Wait.Until(() => Shown.Contains("plain.png"), "the batch");
        Shown.Should().Equal("sea.png", "night.png", "plain.png");
        Rows.Should().Equal("* smile 3", "long_hair 2", "beach 1", "cat 1", "nude 1");
    }

    // ---------- SFW mode ----------

    [Fact]
    public async Task InSfwMode_NothingThatIsHidden_IsCountedOrNamed()
    {
        await WithTagsAsync(ContentMode.Sfw);
        Rows.Should().Equal("long_hair 2", "smile 2", "beach 1");

        await Tick("smile");

        Shown.Should().Equal("sea.png", "hill.png");
        _session.View!.Filtered.WithoutTheTags.Should().Be(3, "plain, new and the video");
        _session.View.HiddenBySfw.Should().Be(2);
        (Tags.Named.Single(), Tags.Unnamed.Count).Should().Be(("smile", 0));

        await _session.MarkAsync([Item("hill.png")], true);
        Rows.Should().Equal("* smile 1", "beach 1", "long_hair 1");
    }

    [Fact]
    public async Task ATagTickedInNsfwMode_ThatOnlyHiddenFilesCarry_KeepsFiltering_AndIsNotNamed()
    {
        await WithTagsAsync();
        await Tick("nude", "long_hair", "no_such_tag");
        await _session.UntickAsync(["no_such_tag"]);
        Tags.Named.Should().Equal("nude", "long_hair");

        _mode.Mode = ContentMode.Sfw;

        Shown.Should().BeEmpty();
        Tags.Named.Should().Equal("long_hair");
        Tags.Unnamed.Should().Equal("nude");
        Rows.Should().Equal("* long_hair 0");
        _session.Ticked.Count.Should().Be(2, "it stays ticked");
        _session.View!.Filtered.WithoutTheTags.Should().Be(5);

        _mode.Mode = ContentMode.Nsfw;
        Tags.Named.Should().Equal("nude", "long_hair");
        Tags.Unnamed.Should().BeEmpty();
        Shown.Should().Equal("night.png");

        // The chip's ✕ takes away what it stands for, and nothing else.
        _mode.Mode = ContentMode.Sfw;
        await _session.UntickAsync(Tags.Unnamed);
        _session.Ticked.Names.Should().Equal("long_hair");
        Shown.Should().Equal("sea.png", "hill.png");
    }

    // The other filters are the user's: what they hide may be named.
    [Fact]
    public async Task InSfwMode_ATickedTagOfFilesAnotherFilterHides_IsNamed()
    {
        await WithTagsAsync(ContentMode.Sfw);
        await Tick("beach");

        await _session.SearchAsync("hill");

        Shown.Should().BeEmpty();
        Tags.Named.Should().Equal("beach");
        Rows.Should().Equal("* beach 0");
    }

    [Fact]
    public async Task AMarkAndASwitchOfTheMode_WithTickedTags_AskNobody()
    {
        await WithTagsAsync();
        await Tick("long_hair");
        var reads = _marks.AllTagsReads.Length;
        var gate = Gate();
        _marks.SaveGate = gate.Task;

        _mode.Mode = ContentMode.Sfw;
        Shown.Should().Equal("sea.png", "hill.png");
        var mark = _session.MarkAsync([Item("sea.png")], true);
        Shown.Should().Equal(["hill.png"], "at once, before it is saved");
        Rows.Should().Equal("* long_hair 1", "smile 1");

        _marks.AllTagsReads.Should().HaveCount(reads);
        gate.SetResult();
        await mark;
    }

    // ---------- when it is worked out ----------

    [Fact]
    public async Task NobodyWhoNeedsNoTags_ReadsOrCountsThem()
    {
        TaggedFiles();
        await StartedAsync();
        (_marks.AllTagsReads.Length, Tags).Should().Be((0, GalleryTagsView.NotAsked));

        await _session.ShowTagsAsync(true);
        await Wait.Until(() => Tags.Status == GalleryTagsStatus.Known, "the tags");
        await _session.ShowTagsAsync(false);
        var arrangements = _session.Arrangements;
        Tags.Should().BeSameAs(GalleryTagsView.NotAsked);

        // The index goes on following; this window has no use for it.
        _marks.RateWith(Path.Combine(_fixture.Root, "hill.png"), "sensitive", "cat");
        _marks.RaiseChanged();
        await Wait.Until(() => _index.Current.Version == 2, "the batch");
        await _session.RefreshAsync();
        _session.Arrangements.Should().Be(arrangements);
    }

    [Fact]
    public async Task WithThePanelClosed_TheTickedTagsFilter_AndNothingIsCounted()
    {
        await WithTagsAsync();
        await Tick("nude");
        await _session.ShowTagsAsync(false);

        Shown.Should().Equal("night.png", "bare.png");
        (Tags.List, Tags.Named.Single()).Should().Be((null, "nude"));
        _session.IsTagsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task TheSameAgain_IsNotCountedAgain_AndKeepsItsLists()
    {
        await WithTagsAsync();
        await Tick("smile");
        var (view, arrangements) = (_session.View!, _session.Arrangements);

        await _session.TickAsync("smile", true);
        await _session.TickAsync("nude", false);
        await _session.UntickAsync(["nude"]);
        await _session.ShowTagsAsync(true);
        await _session.RefreshAsync();
        _session.ReadTagsAgain();
        _session.Arrangements.Should().Be(arrangements);
        _session.View.Should().BeSameAs(view);

        // Something else changes, and the tags do not.
        await _session.ChooseAsync(Default with { Group = GalleryGrouping.Month });
        _session.Arrangements.Should().Be(arrangements + 1);
        Tags.Should().BeSameAs(view.Tags);
    }

    [Fact]
    public async Task ATick_IsWorkedOutOffTheCallersThread()
    {
        TaggedFiles();
        var clock = new HeldClock();
        using var session = new GallerySession(
            _list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews), _marks, _index, _stills, _database, _mode, clock);
        await session.StartAsync();
        await session.ShowTagsAsync(true);
        await Wait.Until(() => session.View!.Tags.Status == GalleryTagsStatus.Known, "the tags");
        var before = session.View;
        using var hold = new ManualResetEventSlim();
        clock.Hold = hold;

        var tick = session.TickAsync("beach", true);

        (tick.IsCompleted, session.Ticked.Names.Single(), ReferenceEquals(session.View, before)).Should().Be((false, "beach", true));
        hold.Set();
        await tick;
        session.View!.Shown.Select(i => i.Title).Should().Equal("sea.png");
    }

    // A window of its own, and nothing about it in the settings: the old app never saved it either.
    [Fact]
    public async Task TheTicks_AreThisWindows_AndNeverSaved()
    {
        await WithTagsAsync();
        await Tick("smile");
        using var other = NewSession(_list);
        await other.StartAsync();

        (other.Ticked.Count, other.IsTagsOpen, other.View!.Shown.Count).Should().Be((0, false, 7));
        _settings.SavedGalleryViews.Should().BeEmpty();
    }

    [Fact]
    public async Task ASessionWhoseWindowWent_LetsGoOfTheTags()
    {
        await WithTagsAsync();
        var heard = 0;
        _session.Changed += () => heard++;
        _index.Listeners.Should().Be(1);
        _session.Dispose();
        _index.Listeners.Should().Be(0);

        _marks.RateWith(Path.Combine(_fixture.Root, "plain.png"), "general", "cat");
        _marks.RaiseChanged();
        await Wait.Until(() => _index.Current.Version == 2, "the batch");

        heard.Should().Be(0);
    }

    // ---------- when the tags cannot be told ----------

    [Fact]
    public async Task TagsThatCannotBeReadAnyMore_HideEverything_UntilTheyAreReadAgain()
    {
        await WithTagsAsync();
        await Tick("smile");
        _marks.AllTagsError = new IOException("The disk is asleep.");
        _marks.RaiseChanged();
        await Wait.Until(() => Tags.Status == GalleryTagsStatus.Unreadable, "the failed read");

        Shown.Should().BeEmpty("showing them all would show what the user filtered away");
        _session.View!.Filtered.WithoutTheTags.Should().Be(7);
        (Tags.List, Tags.Named.Single()).Should().Be((null, "smile"));
        _mode.Mode = ContentMode.Sfw;
        (Tags.Named.Count, Tags.Unnamed.Single()).Should().Be((0, "smile"), "nobody can tell that a file carries it which SFW mode leaves");
        _mode.Mode = ContentMode.Nsfw;

        _marks.AllTagsError = null;
        await Wait.Until(() =>
        {
            _session.ReadTagsAgain();
            return Tags.Status == GalleryTagsStatus.Known;
        }, "the tags");
        Shown.Should().Equal("sea.png", "hill.png", "night.png");
    }

    [Fact]
    public async Task ARefresh_AsksForTheTagsAgain_ThatCouldNotBeRead()
    {
        TaggedFiles();
        await StartedAsync();
        _marks.AllTagsError = new IOException("The disk is asleep.");
        await _session.ShowTagsAsync(true);
        await Wait.Until(() => Tags.Status == GalleryTagsStatus.Unreadable, "the failed read");
        Shown.Should().HaveCount(7, "nothing is ticked");

        _marks.AllTagsError = null;
        await Wait.Until(() =>
        {
            _session.RefreshAsync().GetAwaiter().GetResult();
            return Tags.Status == GalleryTagsStatus.Known;
        }, "the tags");
    }

    // While they are read for the first time nobody knows which files carry a tag that was ticked before.
    [Fact]
    public async Task UntilTheTagsAreRead_ATickedTagHidesEverything()
    {
        TaggedFiles();
        await StartedAsync();
        var gate = Gate();
        _marks.AllTagsGate = gate.Task;

        await Tick("smile");
        (Tags.Status, Shown.Count()).Should().Be((GalleryTagsStatus.Reading, 0));

        gate.SetResult();
        await Wait.Until(() => Shown.Count() == 3, "the tags");
    }

    [Theory]
    [InlineData(DatabaseStatus.Opening)]
    [InlineData(DatabaseStatus.Unavailable)]
    public async Task WhileTheLibraryIsNotOpen_NoTagCounts_AndThenByItself(DatabaseStatus status)
    {
        TaggedFiles();
        _database.Status = status;
        await _session.StartAsync();
        await _session.ShowTagsAsync(true);
        await Tick("smile");
        (Tags.Status, Shown.Count(), Tags.List).Should().Be((GalleryTagsStatus.LibraryNotOpen, 0, null));

        _database.SetStatus(DatabaseStatus.Ready);
        await Wait.Until(() => Shown.Count() == 3, "the ratings and the tags");
        Rows.Should().Equal("* smile 3", "long_hair 3", "beach 1", "nude 1");
    }

    // Each hears of the library by itself, and the index may hear of it a moment later than the window: the ratings are known by then. Everything is
    // hidden meanwhile, so the page has to have a reason for it.
    [Fact]
    public async Task AnIndexThatHasNotHeardOfTheOpenLibraryYet_IsStillReading()
    {
        TaggedFiles();
        var opening = new FakeStudioDatabase { Status = DatabaseStatus.Opening };
        using var index = new GalleryTagIndex(_marks, opening);
        using var session = new GallerySession(
            _list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews), _marks, index, _stills, _database, _mode, _clock);
        await session.StartAsync();
        await Wait.Until(() => session.View!.Knowledge.IsKnown, "the ratings");
        await session.TickAsync("smile", true);
        await Wait.Until(() => index.Current.Status == GalleryTagsStatus.LibraryNotOpen, "what the index knows");

        // The view follows the index, and then nothing else changes: a look brings it here if it has not yet.
        await session.RefreshAsync();
        var view = session.View!;
        (view.Tags.Status, view.Shown.Count).Should().Be((GalleryTagsStatus.Reading, 0));
        GalleryWords.TagsNoteText(view.Tags.Status, view.Knowledge).Should().Be("Reading the tags…");

        opening.SetStatus(DatabaseStatus.Ready);
        await Wait.Until(() => session.View!.Shown.Count == 3, "the tags");
        GalleryWords.TagsNoteText(session.View!.Tags.Status, session.View.Knowledge).Should().BeNull();
    }

    // Without the ratings nobody can tell whose tags count, however well those are known.
    [Fact]
    public async Task RatingsThatCannotBeRead_AreTagsThatCannotBeTold()
    {
        await WithTagsAsync();
        _session.RetryWait = (_, _) => Task.CompletedTask;
        _marks.ReadError = new IOException("The disk is asleep.");
        _marks.RaiseChanged();
        await Wait.Until(() => _session.View!.Knowledge.Status == GalleryKnowledgeStatus.Unreadable, "the failed read");
        (Tags.Status, Tags.List).Should().Be((GalleryTagsStatus.Unreadable, null));

        _marks.ReadError = null;
        _session.ReadTagsAgain();
        await Wait.Until(() => Tags.Status == GalleryTagsStatus.Known, "the ratings");
    }

    // ---------- the log (#99) ----------

    [Fact]
    public async Task Log_ATick_IsALineOfNumbers_WithTheNamesAsDetail()
    {
        await WithTagsAsync();

        await Tick("long_hair", "nude");
        await _session.ClearTagsAsync();
        await _session.ClearTagsAsync();

        var line = _log.Line("The tag filter changed (2 tags)");
        (line.Level, line.Detail).Should().Be((LineLevel.Debug, "long_hair\nnude"));
        _log.Line("The tag filter changed (1 tag)").Detail.Should().Be("long_hair");
        _log.Line("The tag filter changed (0 tags)").Detail.Should().BeNull();
        _log.NoMessageHolds("long_hair", "nude", "sea");
    }

    // ---------- the choice itself ----------

    [Fact]
    public void AChoice_IsAValue_InTheOrderItWasTicked()
    {
        var choice = GalleryTagChoice.None.With("b").With("a");

        choice.Names.Should().Equal("b", "a");
        choice.With("a").Should().BeSameAs(choice);
        choice.Without(["c"]).Should().BeSameAs(choice);
        choice.Without(["b", "a"]).Should().BeSameAs(GalleryTagChoice.None);
        choice.Should().Be(GalleryTagChoice.None.With("b").With("a"));
        choice.GetHashCode().Should().Be(GalleryTagChoice.None.With("b").With("a").GetHashCode());
        choice.Should().NotBe(GalleryTagChoice.None.With("a").With("b"), "the page shows them in this order");
        choice.Identity.Should().Be(GalleryTagChoice.None.With("a").With("b").Identity, "they hide the same files");
        (choice.Contains("a"), choice.Contains("A")).Should().Be((true, false));
    }
}
