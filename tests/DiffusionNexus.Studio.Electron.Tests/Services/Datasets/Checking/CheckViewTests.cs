using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Tests.Logging;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>What the Check step shows (#139), from what is known of the version and from the page's pictures.</summary>
public sealed class CheckViewTests : IDisposable
{
    private static readonly DateTime Then = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly DatasetFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private DatasetPictureItem Item(string name, string caption = "a caption", ImageRating rating = ImageRating.None, string? error = null, long length = 100) => new(
        new DatasetItem(new DatasetMedia(name, _fixture.PathOf("set", name), name.EndsWith(".mp4"), length, Then, null), caption, rating, error), new DatasetMediaKeys(),
        new DatasetPreviews(_fixture.Previews));

    private static PictureMeasure Good(MeasureState state = MeasureState.Measured) => new(100, Then, state, 1024, 1024, 1, 1, null, 0, 0, false);

    private static CheckRecord Record(IEnumerable<string> names, params SamePair[] pairs) => CheckRecord.Empty with
    {
        Pictures = names.ToDictionary(n => n, _ => Good(), StringComparer.OrdinalIgnoreCase), Pairs = pairs, IsComplete = true, History = [new CheckedOnce(Then, 100, 0, 0, 0)]
    };

    private static CheckRecord Set(CheckRecord record, string name, PictureMeasure measure) =>
        record with { Pictures = new Dictionary<string, PictureMeasure>(record.Pictures, StringComparer.OrdinalIgnoreCase) { [name] = measure } };

    // ---------- the view ----------

    [Fact]
    public void WhatIsNotJudged_IsCounted_AndSaid()
    {
        DatasetPictureItem[] items =
            [Item("a.png", "one"), Item("new.png", "two"), Item("other.png", "three", length: 200), Item("moves.gif", "four"), Item("trash.png", rating: ImageRating.Trash), Item("clip.mp4"), Item("shut.png", "", error: "In use")];
        var record = Set(Record(["a.png", "other.png", "trash.png", "shut.png"]), "moves.gif", Good(MeasureState.Animated));

        var view = CheckView.Of(record, items, LoraKind.Style);

        (view.Videos, view.Animated, view.Trash, view.NotMeasured, view.UnreadCaptions).Should().Be((1, 1, 1, 2, 1));
        (view.Summary.Judged, view.Kind, view.WasChecked).Should().Be((2, LoraKind.Style, true));
        view.Findings.Should().NotContain(f => f.Kind == CheckKind.NoCaption, "a caption that cannot be read is not a missing one");
        CheckWords.LeftOut(view).Should().Equal(
            "With fewer than 10 pictures captions cannot be compared with them.",
            "2 pictures were not looked at: they are new, were changed since the check, or could not be opened.",
            "1 caption cannot be read right now, so nothing is said about it.",
            "1 picture moves. Studio checks still pictures only.",
            "1 video is not checked.");
    }

    // ---------- captions against pictures (#141) ----------

    private List<DatasetPictureItem> Captioned(int count) => [.. Enumerable.Range(0, count).Select(i => Item($"{i:00}.png", MadeScores.CaptionOf(i)))];

    private static WordScores ScoresOf(IEnumerable<DatasetPictureItem> items) => MadeScores.For(items.Select(i => i.Key));

    private static CheckRun Run(CheckPhase phase, CheckEnd end = CheckEnd.None, string? notCompared = null) => new(1, "f", phase, 3, 12, end, null, null, null, notCompared);

    [Fact]
    public void WithEveryCaptionCompared_ItIsReady()
    {
        var items = Captioned(12);

        var view = CheckView.Of(Record(items.Select(i => i.Key)), items, LoraKind.Style, ScoresOf(items));

        (view.Summary.Verdict, view.Captions, view.NotCompared, view.CannotSay).Should().Be((CheckVerdict.Ready, 12, 0, 0));
        CheckWords.LeftOut(view).Should().Equal("The captions were compared with what the tagger sees in their pictures.");
    }

    public static TheoryData<string> WhyNotReady => ["stopped", "new", "unread", "moves", "video", "not compared", "cannot say", "few"];

    [Theory]
    [MemberData(nameof(WhyNotReady))]
    public void WhileSomethingWasNotChecked_ItIsReadyOnlyAsFar(string why)
    {
        var items = Captioned(why == "few" ? 9 : 12);
        var scores = ScoresOf(why == "not compared" ? items.Take(11) : items);
        var record = Record(items.Select(i => i.Key)) with { IsComplete = why != "stopped" };
        switch (why)
        {
            case "new": items.Add(Item("new.png", "")); break;
            case "unread": items[3] = Item("03.png", "", error: "In use"); break;
            case "moves": record = Set(record, "03.png", Good(MeasureState.Animated)); break;
            case "video": items.Add(Item("clip.mp4")); break;
            case "cannot say": items[3] = Item("03.png", "un, deux, trois"); break;
        }

        CheckView.Of(record, items, LoraKind.Style, scores).Summary.Verdict.Should().Be(CheckVerdict.ReadyAsFar);
    }

    [Fact]
    public void NothingToCompare_IsNothingMissing()
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 12).Select(i => Item($"{i:00}.png", ""))];
        var view = CheckView.Of(Record(items.Select(i => i.Key)), items, LoraKind.Style, WordScores.None);

        (view.Captions, view.NotCompared).Should().Be((0, 0));

        // But what repeats in the pictures can be seen without a caption (#199).
        (view.NotSeen, view.Stills).Should().Be((12, 12));
        CheckWords.LeftOut(view).Should().Equal("Nobody has looked at what repeats in the pictures.");

        // The line stays when it has looked, or the rows below would move after a minute of work on them.
        CheckWords.LeftOut(view, Run(CheckPhase.Reading)).Should().Equal("The tagger is looking at the pictures.");
        CheckWords.LeftOut(CheckView.Of(Record(items.Select(i => i.Key)), items, LoraKind.Style, ScoresOf(items))).Should().Equal("The tagger has looked at what repeats in the pictures.");
        CheckWords.LeftOut(CheckView.Of(Record(items.Select(i => i.Key)), items, LoraKind.Style, ScoresOf(items.Take(5)))).Should().Equal("The tagger has looked at 5 of 12 pictures.");
        CheckWords.LeftOut(view, Run(CheckPhase.Loading, CheckEnd.Done, "It could not be started.")).Should().Equal("Nobody has looked at what repeats in the pictures. It could not be started.");
        CheckWords.LeftOut(CheckView.Of(Record(items.Take(9).Select(i => i.Key)), items[..9], LoraKind.Style, WordScores.None)).Should().BeEmpty("with 9 pictures nothing repeats or varies");
    }

    [Fact]
    public void WhatWasNotCompared_IsSaid_WithWhy()
    {
        var items = Captioned(12);
        var record = Record(items.Select(i => i.Key));
        var view = CheckView.Of(record, items, LoraKind.Style, ScoresOf(items.Take(11)));

        CheckWords.LeftOut(view).Should().Equal("1 caption was not compared with its picture.");
        CheckWords.LeftOut(view, Run(CheckPhase.Loading, CheckEnd.Done, "The download failed.")).Should().Equal("1 caption was not compared with its picture. The download failed.");
        CheckWords.LeftOut(CheckView.Of(record, items, LoraKind.Style, WordScores.None)).Should().Equal("12 captions were not compared with their pictures.");

        items[3] = Item("03.png", "un, deux, trois");
        CheckWords.LeftOut(CheckView.Of(record, items, LoraKind.Style, ScoresOf(items))).Should().Equal("1 caption has too few words the tagger knows to be compared.");
    }

    // The rule counts pictures, and so does the sentence.
    [Fact]
    public void AFewCaptionsOfManyPictures_AreCompared_AndNotCalledTooFew()
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 12).Select(i => Item($"{i:00}.png", i < 5 ? MadeScores.CaptionOf(i switch { 0 => 1, 1 => 0, _ => i }) : ""))];
        var record = Record(items.Select(i => i.Key));

        var view = CheckView.Of(record, items, LoraKind.Style, ScoresOf(items));

        view.Findings.Count(f => f.Kind == CheckKind.WrongCaption).Should().Be(2);
        CheckWords.LeftOut(view).Should().Equal("The captions were compared with what the tagger sees in their pictures.");
        CheckWords.LeftOut(CheckView.Of(record, items, LoraKind.Style, WordScores.None)).Should().Equal("5 captions were not compared with their pictures, and 7 more pictures were not looked at by the tagger.");
        CheckWords.LeftOut(CheckView.Of(record, items, LoraKind.Style, ScoresOf(items.Take(5)))).Should().Equal("The tagger has looked at 5 of 12 pictures.");
    }

    // One line before, during and after: the rows under it do not move while the tagger works.
    [Fact]
    public void WhileTheTaggerWorks_TheLineIsOneToo()
    {
        var items = Captioned(12);
        var view = CheckView.Of(Record(items.Select(i => i.Key)), items, LoraKind.Style, WordScores.None);

        foreach (var phase in new[] { CheckPhase.Fetching, CheckPhase.Loading, CheckPhase.Reading })
            CheckWords.LeftOut(view, Run(phase)).Should().Equal("The captions are being compared with their pictures.");
    }

    [Fact]
    public void OtherScores_AreAnotherView()
    {
        var items = Captioned(12);
        var record = Record(items.Select(i => i.Key));
        var scores = ScoresOf(items);
        var view = CheckView.Of(record, items, LoraKind.Style, scores);

        CheckView.Of(record, items, LoraKind.Style, scores, view).Should().BeSameAs(view);
        CheckView.Of(record, items, LoraKind.Style, WordScores.None, view).Should().NotBeSameAs(view);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a text")]
    public void ACaptionThatCanBeReadAgain_IsKnown(string text)
    {
        var item = Item("a.png", "", error: "In use");

        item.Refresh(new DatasetItem(item.Media, "", ImageRating.None, "In use"), ratingsRead: true);
        (item.IsCaptionUnreadable, item.CaptionNote!.Text).Should().Be((true, "In use"));

        item.Refresh(new DatasetItem(item.Media, text, ImageRating.None), ratingsRead: true);
        (item.IsCaptionUnreadable, item.SavedCaption).Should().Be((false, text));
        item.CaptionNote.Should().BeNull();
    }

    [Fact]
    public void AStoppedCheck_SaysSo()
    {
        var record = Record(["a.png"]) with { IsComplete = false };

        CheckWords.LeftOut(CheckView.Of(record, [Item("a.png")], LoraKind.Character))[1].Should().Be("The check was stopped before all pictures were compared with each other.");
        CheckWords.LeftOut(CheckView.Of(record, [Item("a.png"), Item("b.png")], LoraKind.Character))[1].Should().Be("The check was stopped: 1 picture was not looked at.");
    }

    [Fact]
    public void WhatTheUserSays_WinsOverTheProposal()
    {
        var record = Record(["a.png"]) with { Settings = new CheckSettings(LoraKind.Concept, TrainingModel.Sd15, "") };

        CheckView.Of(record, [Item("a.png")], LoraKind.Style).Kind.Should().Be(LoraKind.Concept);
    }

    // The page is drawn many times a second while something runs, and a version may have thousands of pictures.
    [Fact]
    public void TheSameKnowledge_IsNotWorkedOutTwice()
    {
        var record = Record(["a.png", "b.png"]);
        DatasetPictureItem[] items = [Item("a.png"), Item("b.png")];
        var view = CheckView.Of(record, items, LoraKind.Style);

        CheckView.Of(record, items, LoraKind.Style, null, view).Should().BeSameAs(view);

        // Each look at the folder reads the file again.
        var read = record with { Pictures = new Dictionary<string, PictureMeasure>(record.Pictures), Fine = new HashSet<string>(record.Fine), History = [.. record.History] };
        CheckView.Of(read, items, LoraKind.Style, null, view).Should().BeSameAs(view);
        CheckView.Of(record with { Fine = new HashSet<string> { "a" } }, items, LoraKind.Style, null, view).Should().NotBeSameAs(view);
        CheckView.Of(record with { Pairs = [new("a.png", "b.png", SameHow.File)] }, items, LoraKind.Style, null, view).Should().NotBeSameAs(view);
        CheckView.Of(record with { History = [.. record.History, new CheckedOnce(Then.AddDays(1), 100, 0, 0, 0)] }, items, LoraKind.Style, null, view).Should().NotBeSameAs(view);
        CheckView.Of(record, items, LoraKind.Character, null, view).Should().NotBeSameAs(view);
        items[0].TakeCaption("another");
        CheckView.Of(record, items, LoraKind.Style, null, view).Should().NotBeSameAs(view);
    }

    [Theory]
    [InlineData("Characters", LoraKind.Character)]
    [InlineData("my STYLES", LoraKind.Style)]
    [InlineData("Concept", LoraKind.Concept)]
    [InlineData("Cars", LoraKind.Character)]
    [InlineData(null, LoraKind.Character)]
    public void TheCategory_ProposesTheKind(string? category, LoraKind kind) => CheckView.Proposed(category).Should().Be(kind);

    // ---------- its rows ----------

    // 12 pictures: a is small and has no caption, b and c are the same, d has a note.
    private (CheckRecord Record, List<DatasetPictureItem> Items) Mixed()
    {
        List<DatasetPictureItem> items = [Item("a.png", ""), .. "bcdefghijkl".Select(n => Item($"{n}.png", $"{n} stands somewhere.")) ];
        var record = Record(items.Select(i => i.Key), new SamePair("b.png", "c.png", SameHow.File));
        record = Set(record, "a.png", Good() with { Width = 300, Height = 300 });
        return (Set(record, "d.png", Good() with { Width = 3000, Height = 1000 }), items);
    }

    [Fact]
    public void TheFilters_GroupTheFindings_OneRowForAPicture()
    {
        var (record, items) = Mixed();
        var view = CheckView.Of(record, items, LoraKind.Character);

        CheckRows.Of(view, CheckFilter.All).Select(r => (r.Key, r.Findings.Count)).Should().Equal(("a.png", 2), ("SamePicture|b.png|c.png", 1));
        CheckRows.Of(view, CheckFilter.Caption).Select(r => (r.Key, r.Findings.Single().Finding.Kind)).Should().Equal(("a.png", CheckKind.NoCaption));
        CheckRows.Of(view, CheckFilter.Picture).Select(r => (r.Key, r.Findings.Single().Finding.Kind)).Should().Equal(("a.png", CheckKind.TooSmall));
        CheckRows.Of(view, CheckFilter.Twice).Should().ContainSingle();
        CheckRows.Of(view, CheckFilter.Notes).Select(r => r.Key).Should().Equal("d.png");
        CheckRows.Of(view, CheckFilter.Ignored).Should().BeEmpty();
    }

    [Fact]
    public void WhatIsFine_IsInItsOwnFilterAlone()
    {
        var (record, items) = Mixed();
        var twice = CheckView.Of(record, items, LoraKind.Character).Findings.Single(f => f.Kind == CheckKind.SamePicture);

        var view = CheckView.Of(record with { Fine = new HashSet<string> { twice.Fingerprint } }, items, LoraKind.Character);

        CheckRows.Of(view, CheckFilter.All).Select(r => r.Key).Should().Equal("a.png");
        CheckRows.Of(view, CheckFilter.Ignored).Select(r => r.Key).Should().Equal(twice.Id);
    }

    // "It's fine" was said of the old text. The new one has the same fault.
    [Fact]
    public void AnIgnoredFindingThatHoldsForTheNewText_CountsAgain()
    {
        List<DatasetPictureItem> items = [.. "abcdefghijkl".Select(n => Item($"{n}.png", n == 'a' ? "I'm sorry, I can't help with that." : $"sks, {n} stands somewhere."))];
        var record = Record(items.Select(i => i.Key)) with { Settings = CheckSettings.Default with { Trigger = "sks" } };
        var missing = CheckView.Of(record, items, LoraKind.Character).Findings.Single();
        record = record with { Fine = new HashSet<string> { missing.Fingerprint } };
        var rows = CheckRows.Of(CheckView.Of(record, items, LoraKind.Character), CheckFilter.Ignored);

        items[0] = Item("a.png", "I am unable to describe this.");
        var view = CheckView.Of(record, items, LoraKind.Character);
        var row = CheckRows.Merge(rows, view, items, CheckFilter.Ignored).Should().ContainSingle().Subject;

        view.Summary.Fixes.Should().Be(1);
        row.State.Should().Be(CheckRowState.CountsAgain);
        view.Findings.Should().Contain(row.Findings.Single().Finding, "a click on it is about the finding as it is now");
    }

    [Fact]
    public void APictureThatChangesItsGroup_LeavesBothRowsTrue()
    {
        string[] captions = ["one", "one", "one", "two", "two", "c", "d", "e", "f", "g"];
        List<DatasetPictureItem> items = [.. captions.Select((c, i) => Item($"{i}.png", $"{c} stands."))];
        var record = Record(items.Select(i => i.Key));
        var rows = CheckRows.Of(CheckView.Of(record, items, LoraKind.Character), CheckFilter.All);

        items[0] = Item("0.png", "two stands.");
        rows = CheckRows.Merge(rows, CheckView.Of(record, items, LoraKind.Character), items, CheckFilter.All);

        rows.Select(r => (string.Join(",", r.Findings.Single().Finding.Pictures), r.State)).Should().Equal(("1.png,2.png", CheckRowState.Open), ("0.png,3.png,4.png", CheckRowState.Open));
    }

    // While the engine writes captions, the page merges with each one. In processor cycles, because the PC does other things too.
    [Fact]
    public void ManySettledRows_AreNotSlow()
    {
        // The compiler makes its better code only after some rounds: without them the first of the two is measured with the worse one.
        for (var i = 0; i < 40; i++) Work(50);
        Work(800).Should().BeLessThan(9 * Work(200));

        long Work(int count)
        {
            List<DatasetPictureItem> items = [.. Enumerable.Range(0, count).Select(i => Item($"{i}.png", i % 2 == 0 ? $"{i} stands." : ""))];
            var record = Record(items.Select(i => i.Key));
            var rows = CheckRows.Of(CheckView.Of(record, items, LoraKind.Character), CheckFilter.All);
            List<DatasetPictureItem> written = [.. items.Select((item, i) => i % 4 == 1 ? Item(item.Key, $"{i} stands.") : item)];
            var view = CheckView.Of(record, written, LoraKind.Character);
            return Enumerable.Range(0, 3).Min(_ => ThreadWork.Of(() => CheckRows.Merge(rows, view, written, CheckFilter.All)));
        }
    }

    // The user is at the row, with the mouse or in its box: it stays where it is, and says what became of it.
    [Fact]
    public void ARowStays_WhenItsFindingsAreGone()
    {
        var (record, items) = Mixed();
        var rows = Merged(null, record, items);

        items[0].TakeCaption("a text");
        rows = Merged(rows, record, items);
        rows.Select(r => (r.Key, r.State)).Should().Equal(("a.png", CheckRowState.Open), ("SamePicture|b.png|c.png", CheckRowState.Open));
        rows[0].Findings.Select(f => (f.Finding.Kind, f.State)).Should().Equal((CheckKind.NoCaption, CheckRowState.InOrder), (CheckKind.TooSmall, CheckRowState.Open));
        rows[0].HasCaptionBox.Should().BeTrue("Undo is in it");

        items[0].Rating = ImageRating.Trash;
        items[1].Rating = ImageRating.Trash;
        rows = Merged(rows, record, items);
        rows.Select(r => r.State).Should().Equal(CheckRowState.Trash, CheckRowState.InOrder);
        rows[1].Pictures.Should().Equal("b.png", "c.png");

        items[0].Rating = ImageRating.None;
        rows = Merged(rows, record, items);
        rows[0].State.Should().Be(CheckRowState.Open);

        rows = Merged(rows, record, items.Skip(1).ToList());
        rows[0].State.Should().Be(CheckRowState.Gone);
        rows = Merged(rows, record with { Pictures = new Dictionary<string, PictureMeasure>() }, items);
        rows[0].State.Should().Be(CheckRowState.Changed);
    }

    [Fact]
    public void AnIgnoredRow_CanBeTakenBack_InBothFilters()
    {
        var (record, items) = Mixed();
        var twice = CheckView.Of(record, items, LoraKind.Character).Findings.Single(f => f.Kind == CheckKind.SamePicture);
        var fine = record with { Fine = new HashSet<string> { twice.Fingerprint } };

        var rows = Merged(Merged(null, record, items), fine, items);
        (rows[1].State, rows[1].Findings.Single().Finding.Fingerprint).Should().Be((CheckRowState.Ignored, twice.Fingerprint));

        rows = Merged(Merged(null, fine, items, CheckFilter.Ignored), record, items, CheckFilter.Ignored);
        rows.Single().State.Should().Be(CheckRowState.CountsAgain);
    }

    // A group of three with one in the Trash is still the same finding; and what is new comes last, so that nothing moves under the mouse.
    [Fact]
    public void AGroupThatShrinks_KeepsItsRow_AndNewRowsComeLast()
    {
        var (record, items) = Mixed();
        record = record with { Pairs = [new("b.png", "c.png", SameHow.File), new("c.png", "e.png", SameHow.File)] };
        var rows = Merged(null, record, items);

        items[1].Rating = ImageRating.Trash;
        items[0].TakeCaption("a text");
        items[2].TakeCaption("");
        rows = Merged(rows, record, items);

        rows.Select(r => r.Key).Should().Equal("a.png", "SamePicture|b.png|c.png|e.png", "c.png");
        rows[1].Pictures.Should().Equal("b.png", "c.png", "e.png");
        rows[1].Findings.Single().Finding.Pictures.Should().Equal("c.png", "e.png");
    }

    // ---------- rows of what the tagger sees (#141) ----------

    // That nobody can say it any more is not that it is right.
    [Theory]
    [InlineData("a word alone", CheckRowState.Unknown)]
    [InlineData("too few pictures", CheckRowState.Unknown)]
    [InlineData("no scores", CheckRowState.Unknown)]
    [InlineData("cannot be read", CheckRowState.Unknown)]
    [InlineData("right", CheckRowState.InOrder)]
    public void AWrongCaptionThatCannotBeComparedAnyMore_IsNotInOrder(string what, CheckRowState state)
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 10).Select(i => Item($"{i:00}.png", MadeScores.CaptionOf(i switch { 0 => 1, 1 => 0, _ => i })))];
        var (record, scores) = (Record(items.Select(i => i.Key)), ScoresOf(items));
        var rows = CheckRows.Of(CheckView.Of(record, items, LoraKind.Character, scores), CheckFilter.All);
        rows.Should().HaveCount(2);

        switch (what)
        {
            case "a word alone": items[0] = Item("00.png", "mychar"); break;
            case "too few pictures": items[1].Rating = ImageRating.Trash; break;
            case "no scores": scores = WordScores.None; break;
            case "cannot be read": items[0] = Item("00.png", "", error: "In use"); break;
            default: items[0] = Item("00.png", MadeScores.CaptionOf(0)); break;
        }

        rows = CheckRows.Merge(rows, CheckView.Of(record, items, LoraKind.Character, scores), items, CheckFilter.All);
        rows[0].State.Should().Be(state);
    }

    [Fact]
    public void Writing_IsNotInOrder_WhenItsPictureHasNoScoresAnyMore()
    {
        var items = Captioned(12);
        var record = Record(items.Select(i => i.Key));
        var words = MadeScores.Words(12, "watermark");
        var scores = new WordScores(words, items.Select((item, i) => (item.Key, i)).ToDictionary(p => p.Key, p => MadeScores.Of(p.i, words, p.i == 3 ? ["watermark"] : [])));
        var rows = CheckRows.Of(CheckView.Of(record, items, LoraKind.Character, scores), CheckFilter.Notes);
        rows.Single().Findings.Single().Finding.Kind.Should().Be(CheckKind.Writing);

        CheckRows.Merge(rows, CheckView.Of(record, items, LoraKind.Character), items, CheckFilter.Notes).Single().State.Should().Be(CheckRowState.Unknown);
        items[3] = Item("03.png", $"{MadeScores.CaptionOf(3)}, with a watermark");
        CheckRows.Merge(rows, CheckView.Of(record, items, LoraKind.Character, scores), items, CheckFilter.Notes).Single().State.Should().Be(CheckRowState.InOrder);
    }

    // Minutes after the rows were listed: one that grows pushes those under it away from the mouse.
    [Fact]
    public void WhatTheTaggerFindsOfAListedPicture_IsARowOfItsOwn_AtTheEnd()
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 12).Select(i => Item($"{i:00}.png", MadeScores.CaptionOf(i switch { 0 => 1, 1 => 0, _ => i })))];
        var record = Set(Set(Record(items.Select(i => i.Key)), "00.png", Good() with { Width = 300, Height = 300 }), "05.png", Good() with { Width = 300, Height = 300 });
        var quick = CheckView.Of(record, items, LoraKind.Character);
        var before = CheckRows.Of(quick, CheckFilter.All);
        before.Select(r => r.Key).Should().Equal("00.png", "05.png");

        var view = CheckView.Of(record, items, LoraKind.Character, ScoresOf(items));
        var rows = CheckRows.Merge(before, view, items, CheckFilter.All, quick);

        rows.Take(2).Should().BeEquivalentTo(before, o => o.WithStrictOrdering());
        rows.Skip(2).Select(r => (r.Pictures.Single(), r.Findings.Single().Finding.Kind, r.HasCaptionBox)).Should().Equal(
            ("00.png", CheckKind.WrongCaption, true), ("01.png", CheckKind.WrongCaption, true));
        rows.Select(r => r.Key).Should().OnlyHaveUniqueItems();

        // Each goes on for itself.
        items[0].TakeCaption($"{MadeScores.CaptionOf(0)}, and more");
        var now = CheckView.Of(record, items, LoraKind.Character, ScoresOf(items));
        rows = CheckRows.Merge(rows, now, items, CheckFilter.All, view);
        rows.Select(r => r.State).Should().Equal(CheckRowState.Open, CheckRowState.Open, CheckRowState.InOrder, CheckRowState.Open);

        // What his own text brings up belongs where he wrote it.
        items[0].TakeCaption("");
        rows = CheckRows.Merge(rows, CheckView.Of(record, items, LoraKind.Character, ScoresOf(items)), items, CheckFilter.All, now);
        rows.Should().HaveCount(4);
        rows[2].Findings.Select(f => f.Finding.Kind).Should().Equal(CheckKind.WrongCaption, CheckKind.NoCaption);
        CheckRows.Of(CheckView.Of(record, items, LoraKind.Character, ScoresOf(items)), CheckFilter.All).Select(r => r.Pictures.Single()).Should().OnlyHaveUniqueItems();
    }

    private static IReadOnlyList<CheckRow> Merged(IReadOnlyList<CheckRow>? before, CheckRecord record, IReadOnlyList<DatasetPictureItem> items, CheckFilter filter = CheckFilter.All)
    {
        var view = CheckView.Of(record, items, LoraKind.Character);
        return before is null ? CheckRows.Of(view, filter) : CheckRows.Merge(before, view, items, filter);
    }
}
