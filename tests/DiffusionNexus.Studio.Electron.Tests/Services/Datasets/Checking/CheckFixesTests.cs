using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Captions;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>Who can solve what the check has found (#220).</summary>
public sealed class CheckFixesTests : IDisposable
{
    private static readonly DateTime Then = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly DatasetFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private DatasetPictureItem Item(string name, string caption, string? error = null) => new(
        new DatasetItem(new DatasetMedia(name, _fixture.PathOf("set", name), false, 100, Then, null), caption, ImageRating.None, error), new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews));

    private const string Refused = "I'm sorry, I can't help with that.";

    private CheckView View(IReadOnlyDictionary<string, WrittenCaption>? written, params (string Name, string Caption, bool IsSmall)[] set)
    {
        var items = set.Select(s => Item(s.Name, s.Caption)).ToList();
        var record = CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "" }, IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, 100, 0, 0, 0)],
            Pictures = set.ToDictionary(s => s.Name, s => new PictureMeasure(100, Then, MeasureState.Measured, s.IsSmall ? 300 : 1024, s.IsSmall ? 300 : 1024, 1, 1, null, 0, 0, false), StringComparer.OrdinalIgnoreCase)
        };
        return CheckView.Of(record, items, LoraKind.Character, written: written);
    }

    private static IReadOnlyList<CheckKind> Of(CheckView view, params Solver[] solvers) => [.. view.Open.Where(f => solvers.Contains(view.Fixes.Of(f))).Select(f => f.Kind)];

    private static Dictionary<string, WrittenCaption> Written(string picture, string text, long length = 100) => new() { [CheckFixes.KeyOf(picture)] = new WrittenCaption(picture, length, Then, text) };

    private static (string, string, bool)[] Set(params (string, string, bool)[] faults) =>
        [.. Enumerable.Range(0, 20).Select(i => ($"{i:00}.png", $"A robot stands at place number {i}.", false)).ToDictionary(p => p.Item1).Values.Select(p => faults.FirstOrDefault(f => f.Item1 == p.Item1) is { Item1: not null } f ? f : p)];

    [Fact]
    public void WhatTheEngineCanWrite_IsStudios_AndTheRestIsTheUsers()
    {
        var view = View(null, Set(("01.png", "", false), ("02.png", Refused, false), ("03.png", "A robot, close.", true)));

        Of(view, Solver.Studio).Should().BeEquivalentTo([CheckKind.NoCaption, CheckKind.Refusal]);
        Of(view, Solver.You, Solver.Tried).Should().Equal(CheckKind.TooSmall);
        view.Fixes.Pictures.Should().Equal("01.png", "02.png");
    }

    [Fact]
    public void SeveralWithOneCaption_AreAllWrittenAnew()
    {
        var view = View(null, Set(("01.png", "A robot waves to us.", false), ("02.png", "A robot waves to us.", false)));

        Of(view, Solver.Studio).Should().Equal(CheckKind.SameCaption);
        view.Fixes.Pictures.Should().Equal("01.png", "02.png");
    }

    [Theory]
    [InlineData("", CheckKind.NoCaptions)]
    [InlineData("A robot waves to us.", CheckKind.SameCaptionOnAll)]
    public void WhatIsAboutTheWholeSet_IsWrittenForEach(string caption, CheckKind kind)
    {
        var view = View(null, [.. Set().Select(p => (p.Item1, caption, false))]);

        Of(view, Solver.Studio).Should().Equal(kind);
        view.Fixes.Pictures.Should().HaveCount(20);
    }

    // Or "Fix all" would write the same picture for ever.
    [Fact]
    public void WhatStudioHasJustWritten_IsNotWrittenAgain()
    {
        var set = Set(("01.png", "", false), ("02.png", Refused, false));

        var view = View(Written("02.PNG", Refused), set);

        view.Fixes.Pictures.Should().Equal("01.png");
        Of(view, Solver.Tried).Should().Equal(CheckKind.Refusal);
        view.Fixes.Doubted.Should().Equal("02.png");

        // Another text is the user's own by now. Another picture under the name is one the engine has not seen.
        View(Written("02.png", "A robot in the rain."), set).Fixes.Pictures.Should().Equal("01.png");
        View(Written("02.png", Refused, length: 99), set).Fixes.Pictures.Should().Equal("01.png", "02.png");
    }

    // One of two pictures with one caption file was shown to the engine.
    [Fact]
    public void ItsTwin_IsWrittenToo()
    {
        var view = View(Written("02.webp", Refused, length: 7), Set(("02.png", Refused, false)));

        Of(view, Solver.Tried).Should().Equal(CheckKind.Refusal);
    }

    [Fact]
    public void WhatCannotBeRead_IsNotStudios()
    {
        var set = Set(("01.png", "", false), ("02.png", Refused, false));
        var record = View(null, set).Record;
        record = record with { Pictures = new Dictionary<string, PictureMeasure>(record.Pictures, StringComparer.OrdinalIgnoreCase) { ["01.png"] = record.Pictures["01.png"] with { State = MeasureState.Unreadable } } };
        var items = set.Select(s => s.Item1 == "02.png" ? Item(s.Item1, "", "In use") : Item(s.Item1, s.Item2)).ToList();

        var view = CheckView.Of(record, items, LoraKind.Character);

        view.Fixes.Pictures.Should().BeEmpty("the engine reads neither the picture, nor is a caption replaced that nobody can read");
        var missing = view.Open.Single(f => f.Kind == CheckKind.NoCaption);
        CheckWords.Solution(missing, view.Fixes.Of(missing)).Should().Be(("You:", "write one. The engine cannot read this picture."));
    }

    [Fact]
    public void WhenOneCaptionOnAllCannotBeReadForOne_ThatOneIsLeftOut()
    {
        var record = View(null, [.. Set().Select(p => (p.Item1, "A robot waves to us.", false))]).Record;
        var items = Set().Select(s => Item(s.Item1, "A robot waves to us.", s.Item1 == "07.png" ? "In use" : null)).ToList();

        var fixes = CheckView.Of(record, items, LoraKind.Character).Fixes;

        fixes.Pictures.Should().HaveCount(19).And.NotContain("07.png");
    }

    [Fact]
    public void WhatCountsForNothing_IsNotWritten() => View(null, Set(("01.png", "The image shows a robot at a gate.", false))).Fixes.Pictures.Should().BeEmpty();

    [Fact]
    public void WhatWasCalledFine_IsNotWritten()
    {
        var set = Set(("01.png", Refused, false));
        var view = View(null, set);
        var fine = view.Record with { Fine = view.Open.Select(f => f.Fingerprint).ToHashSet() };

        CheckView.Of(fine, [.. set.Select(s => Item(s.Item1, s.Item2))], LoraKind.Character).Fixes.Pictures.Should().BeEmpty();
    }

    // A view is kept while nothing changes, and this is a change.
    [Fact]
    public void AnotherText_IsAnotherView()
    {
        var set = Set(("02.png", Refused, false));
        var view = View(null, set);
        var items = set.Select(s => Item(s.Item1, s.Item2)).ToList();

        CheckView.Of(view.Record, items, LoraKind.Character, before: view).Should().BeSameAs(view);
        CheckView.Of(view.Record, items, LoraKind.Character, before: view, written: Written("02.png", Refused)).Fixes.Pictures.Should().BeEmpty();
    }

    // "It's fine" at one of them, and the other one is its copy.
    [Fact]
    public void OneThatWasCalledFine_IsNotWritten_AlsoWhenAnotherHasTheSame()
    {
        var pictures = Set(("01.png", "A robot waves to us.", false), ("02.png", "A robot waves to us.", false)).Select(s => new CheckedPicture(s.Item1, 100, Then, s.Item2, new PictureMeasure(100, Then, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false))).ToList();
        CheckFinding Of(CheckKind kind, params string[] names) => View(null, Set(("01.png", "A robot waves to us.", false), ("02.png", "A robot waves to us.", false))).Open.Single() with { Kind = kind, Pictures = names };
        var (same, fine) = (Of(CheckKind.SameCaption, "01.png", "02.png"), Of(CheckKind.WrongCaption, "01.png"));

        var fixes = CheckFixes.Of([same], pictures, null, [fine]);

        fixes.Pictures.Should().Equal("02.png");
        (fixes.Of(same), fixes.Of(fine)).Should().Be((Solver.Studio, Solver.Studio));
    }

    [Theory]
    [InlineData("I'm sorry, but I cannot do that.", Solver.You, false)]
    [InlineData("", Solver.Studio, true)]
    public void WhatTheUserWroteAfterIt_IsHis_AndAnEmptyOneIsStudiosAgain(string now, Solver solver, bool isWritten)
    {
        var view = View(Written("02.png", Refused), Set(("02.png", now, false)));

        Of(view, solver).Should().ContainSingle();
        view.Fixes.Pictures.Contains("02.png").Should().Be(isWritten);
        view.Fixes.Doubted.Should().BeEmpty();
    }

    // The finding names the other one of two pictures with one caption file.
    [Fact]
    public void ADoubtAboutTheTwin_IsSaidInTheResult()
    {
        var target = new CaptionTarget(new DatasetMedia("01.png", @"X:\Set\V1\01.png", false, 1, Then, null), "");
        var version = new DatasetVersion(1, @"X:\Set\V1", false, "", true, null, 1, 0, 0, 0, null);
        var run = EngineStates.Run(new CaptionOrder("Set", version, [target], new CaptionWish("x", "", null, "")), CaptionRunEnd.Done, (CaptionStep.Written, "A robot."));

        FixWords.Done(run, new HashSet<string> { "01.WEBP" }).Should().Be("1 caption written. 1 is still doubted: see “Only you”.");
    }
}
