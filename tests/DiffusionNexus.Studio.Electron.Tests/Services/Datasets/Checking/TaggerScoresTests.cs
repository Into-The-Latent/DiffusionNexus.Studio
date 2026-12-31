using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>What the tagger said of a dataset's pictures, kept as files (#141).</summary>
public sealed class TaggerScoresTests : IDisposable
{
    private static readonly string[] Words = ["red_hair", "beach", "don't_say_\"lazy\""];
    private static readonly Half[] Some = [(Half)0.25, (Half)0.5, Half.One];

    private readonly DatasetFixture _fixture = new();
    private readonly TestLog _log = new();

    public void Dispose() => _fixture.Dispose();

    private string Folder => _fixture.PathOf("cache", "checks");

    private TaggerScores New(string revision = "0123456789") => new(Folder, revision, _log.For<TaggerScores>());

    private static DatasetMedia Media(string name, long length = 100, int minute = 0, string folder = "V1") =>
        new(name, $@"X:\sets\{folder}\{name}", false, length, new DateTime(2026, 1, 1, 8, minute, 0, DateTimeKind.Utc), null);

    [Fact]
    public void WhatWasSaid_IsThereAfterARestart()
    {
        New().Save(Media("a.png"), Words, Some);

        var read = New().Read([Media("a.png"), Media("b.png")]);

        read.Words.Should().Equal(Words);
        read.Of("a.png").Should().Equal(Some);
        read.Has("b.png").Should().BeFalse();
    }

    [Fact]
    public void ItIsOfThatFileAlone_AndOfThatTagger()
    {
        New().Save(Media("a.png"), Words, Some);

        New().Read([Media("a.png", length: 101)]).Count.Should().Be(0);
        New().Read([Media("a.png", minute: 1)]).Count.Should().Be(0);
        New().Read([Media("a.png", folder: "V2")]).Count.Should().Be(0);
        New("abcdefghij").Read([Media("a.png")]).Count.Should().Be(0);
    }

    [Theory]
    [InlineData("*.half", new byte[0])]
    [InlineData("*.half", new byte[] { 3, 0, 0, 0, 1 })]
    [InlineData("*.half", new byte[] { 3, 0, 0, 0, 0, 0x7E, 0, 0, 0, 0 })] // Not a number.
    [InlineData("*.half", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0 })] // Of another list of words.
    [InlineData("*words.txt", new byte[] { 65 })]
    public void ADamagedFile_CountsAsNone(string which, byte[] content)
    {
        New().Save(Media("a.png"), Words, Some);
        File.WriteAllBytes(Directory.GetFiles(Folder, which).Single(), content);

        New().Read([Media("a.png")]).Count.Should().Be(0);
    }

    [Fact]
    public void ACacheThatWasDeleted_IsNothingKnown()
    {
        New().Save(Media("a.png"), Words, Some);
        Directory.Delete(Folder, recursive: true);

        New().Read([Media("a.png")]).Count.Should().Be(0);
    }

    // A full disk, a folder that is a file: the check goes on, and shows what it saw for as long as Studio runs.
    [Fact]
    public void WhatCannotBeWritten_IsKnownAllTheSame()
    {
        _fixture.Write(@"cache\checks", "a file");
        var scores = New();

        scores.Save(Media("a.png"), Words, Some);
        scores.Save(Media("b.png"), Words, Some);

        scores.Read([Media("a.png"), Media("b.png")]).Count.Should().Be(2);
        _log.Messages.Count(m => m == "What the tagger saw could not be kept.").Should().Be(1);
        _log.NoMessageHolds("a.png");
    }

    // A second window shows another version meanwhile.
    [Fact]
    public void WhatCannotBeWritten_OutlivesALookAtAnotherVersion()
    {
        _fixture.Write(@"cache\checks", "a file");
        var scores = New();
        scores.Save(Media("a.png"), Words, Some);

        scores.Save(Media("a.png", folder: "V2"), Words, Some);
        scores.Read([Media("a.png", folder: "V2")]).Count.Should().Be(1);

        scores.Read([Media("a.png")]).Count.Should().Be(1);
    }

    // The page compares instances, and works its findings out anew for another one.
    [Fact]
    public void ReadAgain_ItIsTheSameInstance_UntilThereIsSomethingElse()
    {
        var scores = New();
        scores.Save(Media("a.png"), Words, Some);
        DatasetMedia[] both = [Media("a.png"), Media("b.png")];

        var first = scores.Read(both);
        scores.Read(both).Should().BeSameAs(first);

        scores.Save(Media("b.png"), Words, Some);
        scores.Read(both).Count.Should().Be(2);
        scores.Read(both[..1]).Count.Should().Be(1);
    }

    [Fact]
    public async Task WhatNobodyAskedForInMonths_IsSwept()
    {
        New().Save(Media("old.png"), Words, Some);
        foreach (var file in Directory.GetFiles(Folder)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-91));
        New().Save(Media("used.png"), Words, Some);
        foreach (var file in Directory.GetFiles(Folder)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-91));
        New().Read([Media("used.png")]).Count.Should().Be(1);

        await New().SweepAsync();

        New().Read([Media("used.png"), Media("old.png")]).Count.Should().Be(1);
        await new TaggerScores(_fixture.PathOf("nowhere"), "0123456789").SweepAsync();
    }
}
