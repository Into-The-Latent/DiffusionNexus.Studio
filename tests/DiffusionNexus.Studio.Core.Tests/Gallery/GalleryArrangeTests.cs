using System.Diagnostics;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Gallery;

/// <summary>What the Gallery's toolbar does to the files (#76): filters that count what they hide, the order, the groups.</summary>
public class GalleryArrangeTests
{
    private const string Root = @"X:\ComfyUI\output";

    // Central Europe, wherever the tests run: an hour ahead of UTC, two in summer.
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static readonly GalleryViewSetting Default = GalleryViewSetting.Default;

    /// <param name="local">When it was created, in Berlin: "2026-12-22 09:30".</param>
    private static GalleryFile File(string relative, string local = "2026-12-20 12:00", string root = Root)
    {
        var path = Path.Combine(root, relative);
        var name = Path.GetFileName(path);
        return new GalleryFile(new DatasetMedia(name, path, name.EndsWith(".mp4"), 1, default, null), Utc(local), root);
    }

    private static DateTime Utc(string local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.Parse(local), Berlin);

    private static GalleryArrangement<GalleryFile> Arrange(
        IReadOnlyList<GalleryFile> files, GalleryViewSetting? view = null, string search = "", string now = "2026-12-22 15:00", bool tagged = false) =>
        GalleryArrange.Arrange(
            files, f => f, f => f.Media.Name.Contains('★'), tagged ? f => f.Media.Name.Contains('#') : null, view ?? Default, search, DateTime.Parse(now), Berlin);

    private static IEnumerable<string> Names(GalleryArrangement<GalleryFile> arranged) => arranged.Items.Select(f => f.Media.Name);

    private static IEnumerable<string> Headings(GalleryArrangement<GalleryFile> arranged) => arranged.Groups.Select(g => g.Heading);

    // ---------- the filters ----------

    [Fact]
    public void Default_ShowsEverything()
    {
        var arranged = Arrange([File("a.png"), File(@"deep\down\b.mp4", "1999-01-01 10:00")]);

        Names(arranged).Should().Equal("a.png", "b.mp4");
        arranged.Groups.Should().BeEmpty();
        arranged.Filtered.Should().Be(default(GalleryFiltered));
    }

    [Theory]
    [InlineData(Root)]
    [InlineData("X:/ComfyUI/output/")]
    [InlineData(@"x:\comfyui\OUTPUT\\")]
    [InlineData(@"X:\ComfyUI\models\..\output")]
    public void WithoutSubFolders_OnlyWhatLiesInTheGalleryFolderItself_HoweverItIsSpelled(string root)
    {
        GalleryFile[] files = [File("a.png") with { Root = root }, File(@"portraits\b.png") with { Root = root }, File(@"portraits\old\c.png") with { Root = root }];

        var arranged = Arrange(files, Default with { IncludeSubFolders = false });

        Names(arranged).Should().Equal("a.png");
        arranged.Filtered.Should().Be(new GalleryFiltered(2, 0, 0, 0, 0, 0));
    }

    [Theory]
    [InlineData(GalleryKinds.All, new[] { "a.png", "b.mp4" }, 0)]
    [InlineData(GalleryKinds.Pictures, new[] { "a.png" }, 1)]
    [InlineData(GalleryKinds.Videos, new[] { "b.mp4" }, 1)]
    public void Kinds(GalleryKinds kinds, string[] names, int hidden)
    {
        var arranged = Arrange([File("a.png"), File("b.mp4")], Default with { Kinds = kinds });

        Names(arranged).Should().Equal(names);
        arranged.Filtered.Should().Be(new GalleryFiltered(0, hidden, 0, 0, 0, 0));
    }

    // From local midnight. 31 March minus three months is 31 December; 31 May minus three has no 31 February.
    [Theory]
    [InlineData(GalleryDateRange.Last10Days, "2026-12-22 15:00", "2026-12-12 00:00")]
    [InlineData(GalleryDateRange.Last30Days, "2026-12-22 15:00", "2026-11-22 00:00")]
    [InlineData(GalleryDateRange.Last10Days, "2026-01-05 00:00", "2025-12-26 00:00")]
    [InlineData(GalleryDateRange.Last3Months, "2026-12-22 23:59", "2026-09-22 00:00")]
    [InlineData(GalleryDateRange.Last3Months, "2027-03-31 08:00", "2026-12-31 00:00")]
    [InlineData(GalleryDateRange.Last3Months, "2026-05-31 08:00", "2026-02-28 00:00")]
    [InlineData(GalleryDateRange.Last6Months, "2026-08-31 08:00", "2026-02-28 00:00")]
    [InlineData(GalleryDateRange.Last6Months, "2026-12-22 15:00", "2026-06-22 00:00")]
    [InlineData(GalleryDateRange.ThisYear, "2026-12-22 15:00", "2026-01-01 00:00")]
    [InlineData(GalleryDateRange.ThisYear, "2026-01-01 00:00", "2026-01-01 00:00")]
    // Across the days the clocks change: still from midnight, not from 23:00 or 01:00.
    [InlineData(GalleryDateRange.Last10Days, "2026-04-02 12:00", "2026-03-23 00:00")]
    [InlineData(GalleryDateRange.Last10Days, "2026-10-30 12:00", "2026-10-20 00:00")]
    [InlineData(GalleryDateRange.Last10Days, "2026-04-08 12:00", "2026-03-29 00:00")]
    [InlineData(GalleryDateRange.Last10Days, "2026-11-04 12:00", "2026-10-25 00:00")]
    public void ADateRange_StartsAtLocalMidnight(GalleryDateRange range, string now, string first)
    {
        var start = File("first.png", first);
        var before = File("before.png") with { CreatedUtc = start.CreatedUtc.AddSeconds(-1) };

        var arranged = Arrange([start, before, File("later.png", now)], Default with { Date = range }, now: now);

        Names(arranged).Should().BeEquivalentTo("first.png", "later.png");
        arranged.Filtered.Should().Be(new GalleryFiltered(0, 0, 1, 0, 0, 0));
    }

    [Theory]
    [InlineData(GalleryDateRange.Last10Days)]
    [InlineData(GalleryDateRange.ThisYear)]
    public void AFileFromTheFuture_IsInEveryRange(GalleryDateRange range) =>
        Names(Arrange([File("a.png", "2031-05-05 10:00")], Default with { Date = range })).Should().Equal("a.png");

    [Theory]
    [InlineData("fox", new[] { "Red_FOX_01.png", "fox.mp4" })]
    [InlineData("FOX_0", new[] { "Red_FOX_01.png" })]
    [InlineData("png", new[] { "png_test.jpg" })]
    [InlineData(".", new[] { "v1.5 cat.jpg" })]
    [InlineData("foxes", new string[0])]
    [InlineData("dogs", new string[0])]
    [InlineData("", new[] { "Red_FOX_01.png", "fox.mp4", "png_test.jpg", "v1.5 cat.jpg" })]
    public void TheSearch_LooksAtTheNameWithoutItsExtension(string search, string[] names)
    {
        GalleryFile[] files = [File(@"dogs\Red_FOX_01.png"), File("fox.mp4"), File("png_test.jpg"), File("v1.5 cat.jpg")];

        var arranged = Arrange(files, search: search);

        Names(arranged).Should().BeEquivalentTo(names);
        arranged.Filtered.Should().Be(new GalleryFiltered(0, 0, 0, 0, 0, 4 - names.Length));
    }

    [Fact]
    public void AFileThatSeveralFiltersHide_IsCountedByTheFirst()
    {
        // Each but the last one is hidden by one filter and by every one after it.
        GalleryFile[] files =
        [
            File(@"sub\old video.mp4", "2020-01-01 10:00"), File("old video.mp4", "2020-01-01 10:00"), File("old.png", "2020-01-01 10:00"),
            File("other.png"), File("other ★.png"), File("other ★#.png"), File("wanted ★#.png")
        ];

        var arranged = Arrange(files,
            Default with { IncludeSubFolders = false, Kinds = GalleryKinds.Pictures, Date = GalleryDateRange.Last30Days, FavoritesOnly = true }, "wanted", tagged: true);

        Names(arranged).Should().Equal("wanted ★#.png");
        arranged.Filtered.Should().Be(new GalleryFiltered(1, 1, 1, 1, 1, 1));
        arranged.Filtered.Total.Should().Be(6);
    }

    [Theory]
    [InlineData(false, new[] { "a ★.png", "b.png", "c ★.mp4" }, 0)]
    [InlineData(true, new[] { "a ★.png", "c ★.mp4" }, 1)]
    public void FavoritesOnly(bool only, string[] names, int hidden)
    {
        var arranged = Arrange([File("a ★.png"), File("b.png"), File("c ★.mp4")], Default with { FavoritesOnly = only });

        Names(arranged).Should().Equal(names);
        arranged.Filtered.Should().Be(new GalleryFiltered(0, 0, 0, hidden, 0, 0));
    }

    [Theory]
    [InlineData(false, "", new[] { "a #.png", "b.png", "fox #.png" }, 0, 0)]
    [InlineData(true, "", new[] { "a #.png", "fox #.png" }, 1, 0)]
    [InlineData(true, "fox", new[] { "fox #.png" }, 1, 1)]
    [InlineData(true, "b", new string[0], 1, 2)]
    public void TheTickedTags_ComeBeforeTheSearch(bool ticked, string search, string[] names, int withoutTheTags, int bySearch)
    {
        var arranged = Arrange([File("a #.png"), File("b.png"), File("fox #.png")], search: search, tagged: ticked);

        Names(arranged).Should().Equal(names);
        arranged.Filtered.Should().Be(new GalleryFiltered(0, 0, 0, 0, withoutTheTags, bySearch));
    }

    // Asking for them costs a look at the index for every file.
    [Fact]
    public void AFileThatAnotherFilterHides_IsNotAskedForItsTags()
    {
        List<string> asked = [];
        GalleryFile[] files = [File("a.png"), File("clip.mp4"), File("old.png", "2020-01-01 10:00")];

        GalleryArrange.Arrange(files, f => f, _ => false, f =>
        {
            asked.Add(f.Media.Name);
            return true;
        }, Default with { Kinds = GalleryKinds.Pictures, Date = GalleryDateRange.Last30Days }, "zebra", DateTime.Parse("2026-12-22 15:00"), Berlin);

        asked.Should().Equal("a.png");
    }

    // Every combination of the choices on one small gallery: shown and hidden are all, and every group's count is its files'.
    [Fact]
    public void TheNumbersAddUp_ForEveryCombination()
    {
        List<GalleryFile> files = [];
        foreach (var folder in new[] { "", @"a\", @"a\b\", @"c\" })
        {
            foreach (var day in new[] { "2026-12-22 08:00", "2026-12-21 08:00", "2026-12-01 08:00", "2026-08-01 08:00", "2025-12-31 23:59", "2019-02-03 04:05" })
                files.AddRange([File($"{folder}fox {day[..10]}.png", day), File($"{folder}cat {day[..10]}.mp4", day), File($"{folder}png ★ {(day.EndsWith("08:00") ? "# " : "")}{day[..10]}.png", day)]);
        }

        var combinations = 0;
        foreach (var sort in Enum.GetValues<GallerySort>())
        foreach (var date in Enum.GetValues<GalleryDateRange>())
        foreach (var group in Enum.GetValues<GalleryGrouping>())
        foreach (var kinds in Enum.GetValues<GalleryKinds>())
        foreach (var subFolders in new[] { true, false })
        foreach (var favorites in new[] { true, false })
        foreach (var tagged in new[] { true, false })
        foreach (var search in new[] { "", "fox", "png", "nothing" })
        {
            combinations++;
            var arranged = Arrange(files, new GalleryViewSetting(sort, date, group, kinds, subFolders, favorites, 180), search, tagged: tagged);
            (arranged.Items.Count + arranged.Filtered.Total).Should().Be(files.Count);
            arranged.Items.Should().OnlyHaveUniqueItems();
            if (favorites) arranged.Items.All(f => f.Media.Name.StartsWith("png ★")).Should().BeTrue();
            else arranged.Filtered.NotFavorites.Should().Be(0);
            if (tagged) arranged.Items.All(f => f.Media.Name.Contains('#')).Should().BeTrue();
            else arranged.Filtered.WithoutTheTags.Should().Be(0);
            var place = 0;
            foreach (var g in arranged.Groups)
            {
                g.Start.Should().Be(place);
                g.Count.Should().BePositive();
                place += g.Count;
            }

            place.Should().Be(group == GalleryGrouping.None ? 0 : arranged.Items.Count);
            arranged.Groups.Select(g => g.Label).Should().OnlyHaveUniqueItems("the grid keys its groups by them");
        }

        combinations.Should().Be(4 * 6 * 6 * 3 * 2 * 2 * 2 * 4);
    }

    // ---------- the order ----------

    [Theory]
    [InlineData(GallerySort.NewestFirst, new[] { "d.png", "A.png", "b.png", "c.png" })]
    [InlineData(GallerySort.OldestFirst, new[] { "c.png", "A.png", "b.png", "d.png" })]
    [InlineData(GallerySort.NameAToZ, new[] { "A.png", "b.png", "c.png", "d.png" })]
    [InlineData(GallerySort.NameZToA, new[] { "d.png", "c.png", "b.png", "A.png" })]
    public void Sorts(GallerySort sort, string[] names)
    {
        GalleryFile[] files = [File("b.png", "2026-12-02 10:00"), File("d.png", "2026-12-03 10:00"), File("A.png", "2026-12-02 10:00"), File("c.png", "2026-12-01 10:00")];

        Names(Arrange(files, Default with { Sort = sort })).Should().Equal(names);
    }

    [Theory]
    [InlineData(GallerySort.NameAToZ, new[] { @"X:\ComfyUI\output\1\same.png", @"X:\ComfyUI\output\2\SAME.png", @"X:\ComfyUI\output\3\same.png" })]
    [InlineData(GallerySort.NameZToA, new[] { @"X:\ComfyUI\output\3\same.png", @"X:\ComfyUI\output\2\SAME.png", @"X:\ComfyUI\output\1\same.png" })]
    public void FilesOfOneName_AreInTheOrderOfTheirPaths(GallerySort sort, string[] paths) =>
        Arrange([File(@"3\same.png"), File(@"1\same.png"), File(@"2\SAME.png")], Default with { Sort = sort })
            .Items.Select(f => f.Media.Path).Should().Equal(paths);

    // ---------- the groups ----------

    [Fact]
    public void ByDay()
    {
        GalleryFile[] files =
        [
            File("now.png", "2026-12-22 14:59"), File("midnight.png", "2026-12-22 00:00"), File("last night.png", "2026-12-21 23:59"),
            File("before.png", "2026-12-20 12:00"), File("last year.png", "2025-12-20 12:00"), File("tomorrow.png", "2026-12-23 10:00")
        ];

        var arranged = Arrange(files, Default with { Group = GalleryGrouping.Day });

        Headings(arranged).Should().Equal("Dec 23 · 1", "Today · 2", "Yesterday · 1", "Dec 20 · 1", "Dec 20, 2025 · 1");
        Names(arranged).Should().Equal("tomorrow.png", "now.png", "midnight.png", "last night.png", "before.png", "last year.png");
        arranged.Groups[1].Should().Be(new GalleryGroup("Today", 1, 2), "its key holds no count");
    }

    // The clocks went forward on 29 March and back on 25 October 2026.
    [Fact]
    public void ByDay_ADayTheClocksChangedOn_IsOneDay()
    {
        GalleryFile[] files =
        [
            File("a.png", "2026-10-25 00:00"), File("b.png", "2026-10-25 23:59"), File("c.png", "2026-10-26 00:00"),
            File("d.png", "2026-03-29 00:00"), File("e.png", "2026-03-29 23:59"), File("f.png", "2026-03-28 23:59")
        ];

        Headings(Arrange(files, Default with { Group = GalleryGrouping.Day })).Should().Equal("Oct 26 · 1", "Oct 25 · 2", "Mar 29 · 2", "Mar 28 · 1");
    }

    // The ISO year is not always the date's: 2026 has 53 weeks, the last of which reaches into January.
    [Fact]
    public void ByWeek_IsoWeeks()
    {
        GalleryFile[] files =
        [
            File("a.png", "2027-01-04 00:00"), File("b.png", "2027-01-03 23:59"), File("c.png", "2026-12-28 00:00"), File("d.png", "2026-12-27 23:59"),
            File("e.png", "2025-12-29 00:00"), File("f.png", "2026-01-01 12:00"), File("g.png", "2025-12-28 23:59")
        ];

        Headings(Arrange(files, Default with { Group = GalleryGrouping.Week }))
            .Should().Equal("Week 1, 2027 · 1", "Week 53, 2026 · 2", "Week 52, 2026 · 1", "Week 1, 2026 · 2", "Week 52, 2025 · 1");
    }

    [Theory]
    [InlineData(GalleryGrouping.Month, new[] { "December 2026 · 2", "November 2026 · 1", "December 2025 · 1" })]
    [InlineData(GalleryGrouping.Year, new[] { "2026 · 3", "2025 · 1" })]
    public void ByMonthAndYear(GalleryGrouping group, string[] headings)
    {
        GalleryFile[] files =
        [
            File("a.png", "2026-12-01 00:00"), File("b.png", "2026-12-31 23:59"), File("c.png", "2026-11-30 23:59"), File("d.png", "2025-12-31 23:59")
        ];

        Headings(Arrange(files, Default with { Group = group })).Should().Equal(headings);
    }

    [Fact]
    public void ByFolder_UnderTheGalleryFoldersOwnName()
    {
        GalleryFile[] files =
        [
            File(@"portraits\a.png"), File("b.png"), File(@"Anime\old\c.png"), File(@"portraits\d.png"), File("e.png", root: @"E:\"),
            File(@"f\g.png", root: "E:/"), File("h.png", root: @"Z:\Other\output")
        ];

        var arranged = Arrange(files, Default with { Group = GalleryGrouping.Folder });

        // Two gallery folders of one name are one group, as in the old app: a second heading of the same words would say nothing.
        Headings(arranged).Should().Equal("E: · 1", @"E:\f · 1", "output · 2", @"output\Anime\old · 1", @"output\portraits · 2");
        Names(arranged).Should().Equal("e.png", "g.png", "b.png", "h.png", "c.png", "a.png", "d.png");
    }

    [Fact]
    public void AFolderSpelledInTwoWays_IsOneGroup() =>
        Headings(Arrange([File(@"Portraits\a.png"), File(@"portraits\b.png")], Default with { Group = GalleryGrouping.Folder }))
            .Should().ContainSingle().Which.Should().BeEquivalentTo(@"output\portraits · 2");

    [Theory]
    [InlineData(GallerySort.NewestFirst, new[] { "Today", "Yesterday" }, new[] { "z.png", "a.png", "m.png", "b.png" })]
    [InlineData(GallerySort.OldestFirst, new[] { "Yesterday", "Today" }, new[] { "b.png", "m.png", "a.png", "z.png" })]
    [InlineData(GallerySort.NameAToZ, new[] { "Today", "Yesterday" }, new[] { "a.png", "z.png", "b.png", "m.png" })]
    [InlineData(GallerySort.NameZToA, new[] { "Today", "Yesterday" }, new[] { "z.png", "a.png", "m.png", "b.png" })]
    public void DateGroups_FollowASortByDate_AndInsideTheSortDecides(GallerySort sort, string[] labels, string[] names)
    {
        GalleryFile[] files =
        [
            File("a.png", "2026-12-22 08:00"), File("z.png", "2026-12-22 09:00"), File("b.png", "2026-12-21 08:00"), File("m.png", "2026-12-21 09:00")
        ];

        var arranged = Arrange(files, Default with { Sort = sort, Group = GalleryGrouping.Day });

        arranged.Groups.Select(g => g.Label).Should().Equal(labels);
        Names(arranged).Should().Equal(names);
    }

    [Theory]
    [InlineData(GallerySort.NewestFirst, new[] { @"output\a", @"output\b" }, new[] { "2.png", "1.png", "3.png" })]
    [InlineData(GallerySort.OldestFirst, new[] { @"output\a", @"output\b" }, new[] { "1.png", "2.png", "3.png" })]
    [InlineData(GallerySort.NameAToZ, new[] { @"output\a", @"output\b" }, new[] { "1.png", "2.png", "3.png" })]
    [InlineData(GallerySort.NameZToA, new[] { @"output\b", @"output\a" }, new[] { "3.png", "2.png", "1.png" })]
    public void FolderGroups_AreInTheOrderOfTheirNames(GallerySort sort, string[] labels, string[] names)
    {
        GalleryFile[] files = [File(@"b\3.png", "2026-12-22 08:00"), File(@"a\1.png", "2026-12-20 08:00"), File(@"a\2.png", "2026-12-21 08:00")];

        var arranged = Arrange(files, Default with { Sort = sort, Group = GalleryGrouping.Folder });

        arranged.Groups.Select(g => g.Label).Should().Equal(labels);
        Names(arranged).Should().Equal(names);
    }

    [Fact]
    public void AHeading_WritesThousandsWithASeparator() => new GalleryGroup("2026", 0, 12345).Heading.Should().Be("2026 · 12,345");

    [Theory]
    [InlineData(GalleryGrouping.None)]
    [InlineData(GalleryGrouping.Day)]
    [InlineData(GalleryGrouping.Folder)]
    public void NothingLeft_IsAnEmptyList_WithoutAGroup(GalleryGrouping group)
    {
        var arranged = Arrange([File("a.png")], Default with { Group = group }, "zebra");

        (arranged.Items.Count, arranged.Groups.Count, arranged.Filtered).Should().Be((0, 0, new GalleryFiltered(0, 0, 0, 0, 0, 1)));
        Arrange([], Default with { Group = group }).Items.Should().BeEmpty();
    }

    // A loose guard: it is worked out again at every change of the toolbar. The best of a few tries counts: a busy PC can hold up one of them (#128).
    [Theory]
    [InlineData(GallerySort.NameZToA, GalleryGrouping.Folder)]
    [InlineData(GallerySort.NameAToZ, GalleryGrouping.Day)]
    [InlineData(GallerySort.OldestFirst, GalleryGrouping.None)]
    public void AsManyFilesAsTheOwnerHas_TakeLessThanASecond(GallerySort sort, GalleryGrouping group)
    {
        var random = new Random(76);
        GalleryFile[] files = [.. Enumerable.Range(0, 32_000).Select(i =>
            File($@"day{i % 660:000}\ComfyUI_{random.Next(100_000):00000}_.png") with { CreatedUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(random.Next(1_500_000)) })];
        Arrange(files[..100], Default with { Sort = sort, Group = group });

        var best = TimeSpan.MaxValue;
        for (var tries = 0; tries < 5 && best >= TimeSpan.FromSeconds(1); tries++)
        {
            var watch = Stopwatch.StartNew();
            Arrange(files, Default with { Sort = sort, Group = group }, "_").Items.Should().HaveCount(32_000);
            if (watch.Elapsed < best) best = watch.Elapsed;
        }

        best.Should().BeLessThan(TimeSpan.FromSeconds(1));
    }

    // ---------- the setting ----------

    [Fact]
    public void ChoicesOverTheSavedOnes_KeepWhatWasChosen_AndTakeTheRest()
    {
        var saved = new GalleryViewSetting(GallerySort.NameAToZ, GalleryDateRange.ThisYear, GalleryGrouping.Day, GalleryKinds.Videos, false, true, 300);
        var chosen = new GalleryViewSetting(GallerySort.OldestFirst, GalleryDateRange.Last10Days, GalleryGrouping.Folder, GalleryKinds.Pictures, false, true, 120);

        Default.Over(saved).Should().Be(saved);
        chosen.Over(saved).Should().Be(chosen);
        chosen.Over(Default).Should().Be(chosen);
        (Default with { Group = GalleryGrouping.Year }).Over(saved).Should().Be(saved with { Group = GalleryGrouping.Year });
        (Default with { FavoritesOnly = true }).Over(saved with { FavoritesOnly = false }).Should().Be(saved);
    }

    [Theory]
    [InlineData(180, 180)]
    [InlineData(120, 120)]
    [InlineData(119, 120)]
    [InlineData(-5, 120)]
    [InlineData(int.MinValue, 120)]
    [InlineData(360, 360)]
    [InlineData(9999, 360)]
    [InlineData(int.MaxValue, 360)]
    [InlineData(189, 180)]
    [InlineData(190, 200)]
    public void TheTileSize_IsAlwaysOneOfTheSlidersSteps(int size, int kept)
    {
        (Default with { TileSize = size }).TileSize.Should().Be(kept);
        new GalleryViewSetting(GallerySort.NewestFirst, GalleryDateRange.AllTime, GalleryGrouping.None, GalleryKinds.All, true, false, size).TileSize.Should().Be(kept);
    }

    [Fact]
    public void AnotherTileSize_ArrangesNothingAnew()
    {
        Default.ArrangesLike(Default with { TileSize = 300 }).Should().BeTrue();
        Default.ArrangesLike(Default with { TileSize = 300, Group = GalleryGrouping.Day }).Should().BeFalse();
        Default.ArrangesLike(Default with { FavoritesOnly = true }).Should().BeFalse();
        Default.Should().Be(new GalleryViewSetting(GallerySort.NewestFirst, GalleryDateRange.AllTime, GalleryGrouping.None, GalleryKinds.All, true, false, 180));
    }
}
