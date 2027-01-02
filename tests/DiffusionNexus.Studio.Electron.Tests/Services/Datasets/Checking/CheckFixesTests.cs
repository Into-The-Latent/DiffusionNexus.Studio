using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>Who can solve what the check has found (#220).</summary>
public sealed class CheckFixesTests : IDisposable
{
    private static readonly DateTime Then = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly DatasetFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private DatasetPictureItem Item(string name, string caption) => new(
        new DatasetItem(new DatasetMedia(name, _fixture.PathOf("set", name), false, 100, Then, null), caption, ImageRating.None, null), new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews));

    private const string Refused = "I'm sorry, I can't help with that.";

    private CheckView View(IReadOnlyDictionary<string, string>? written, params (string Name, string Caption, bool IsSmall)[] set)
    {
        var items = set.Select(s => Item(s.Name, s.Caption)).ToList();
        var record = CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "" }, IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, 100, 0, 0, 0)],
            Pictures = set.ToDictionary(s => s.Name, s => new PictureMeasure(100, Then, MeasureState.Measured, s.IsSmall ? 300 : 1024, s.IsSmall ? 300 : 1024, 1, 1, null, 0, 0, false), StringComparer.OrdinalIgnoreCase)
        };
        return CheckView.Of(record, items, LoraKind.Character, written: written);
    }

    private static (string, string, bool)[] Set(params (string, string, bool)[] faults) =>
        [.. Enumerable.Range(0, 20).Select(i => ($"{i:00}.png", $"A robot stands at place number {i}.", false)).ToDictionary(p => p.Item1).Values.Select(p => faults.FirstOrDefault(f => f.Item1 == p.Item1) is { Item1: not null } f ? f : p)];

    [Fact]
    public void WhatTheEngineCanWrite_IsStudios_AndTheRestIsTheUsers()
    {
        var fixes = View(null, Set(("01.png", "", false), ("02.png", Refused, false), ("03.png", "A robot, close.", true))).Fixes;

        fixes.Studio.Select(f => f.Kind).Should().BeEquivalentTo([CheckKind.NoCaption, CheckKind.Refusal]);
        fixes.Pictures.Should().Equal("01.png", "02.png");
        fixes.You.Select(f => f.Kind).Should().Contain(CheckKind.TooSmall).And.NotContain([CheckKind.NoCaption, CheckKind.Refusal]);
    }

    [Fact]
    public void SeveralWithOneCaption_AreAllWrittenAnew()
    {
        var fixes = View(null, Set(("01.png", "A robot waves to us.", false), ("02.png", "A robot waves to us.", false))).Fixes;

        fixes.Studio.Should().ContainSingle(f => f.Kind == CheckKind.SameCaption);
        fixes.Pictures.Should().Equal("01.png", "02.png");
    }

    [Fact]
    public void WithoutAnyCaption_AllAreWritten()
    {
        var fixes = View(null, [.. Set().Select(p => (p.Item1, "", false))]).Fixes;

        fixes.Studio.Should().ContainSingle(f => f.Kind == CheckKind.NoCaptions);
        fixes.Pictures.Should().HaveCount(20);
    }

    [Fact]
    public void OneCaptionOnAll_IsWrittenAnewForEach()
    {
        var fixes = View(null, [.. Set().Select(p => (p.Item1, "A robot waves to us.", false))]).Fixes;

        fixes.Studio.Should().ContainSingle(f => f.Kind == CheckKind.SameCaptionOnAll);
        fixes.Pictures.Should().HaveCount(20);
    }

    // Or "Fix all" would write the same picture for ever.
    [Fact]
    public void WhatStudioHasJustWritten_IsNotWrittenAgain()
    {
        var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["02.PNG"] = Refused };
        var set = Set(("01.png", "", false), ("02.png", Refused, false));

        var fixes = View(written, set).Fixes;

        fixes.Pictures.Should().Equal("01.png");
        fixes.You.Should().ContainSingle(f => f.Kind == CheckKind.Refusal);
        fixes.IsTried(fixes.You.Single(f => f.Kind == CheckKind.Refusal)).Should().BeTrue();
        fixes.StillDoubted.Should().Be(1);

        // Another text is another matter.
        written["02.png"] = "A robot in the rain.";
        View(written, set).Fixes.Pictures.Should().Equal("01.png", "02.png");
    }

    [Fact]
    public void WhatCountsForNothing_IsInNeither()
    {
        var fixes = View(null, Set(("01.png", "The image shows a robot at a gate.", false))).Fixes;

        fixes.Studio.Should().BeEmpty();
        fixes.You.Should().NotContain(f => f.Weight == CheckWeight.Note);
    }

    [Fact]
    public void WhatWasCalledFine_IsInNeither()
    {
        var set = Set(("01.png", Refused, false));
        var view = View(null, set);
        var fine = view.Record with { Fine = view.Fixes.Studio.Select(f => f.Fingerprint).ToHashSet() };
        var items = set.Select(s => Item(s.Item1, s.Item2)).ToList();

        CheckView.Of(fine, items, LoraKind.Character).Fixes.Studio.Should().BeEmpty();
    }

    // A view is kept while nothing changes, and this is a change.
    [Fact]
    public void AnotherText_IsAnotherView()
    {
        var set = Set(("02.png", Refused, false));
        var view = View(null, set);
        var items = set.Select(s => Item(s.Item1, s.Item2)).ToList();

        CheckView.Of(view.Record, items, LoraKind.Character, before: view).Should().BeSameAs(view);
        CheckView.Of(view.Record, items, LoraKind.Character, before: view, written: new Dictionary<string, string> { ["02.png"] = Refused }).Fixes.Studio.Should().BeEmpty();
    }
}
