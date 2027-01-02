using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What is kept of a check, in the version's own folder (#139).</summary>
public sealed class CheckFileTests : IDisposable
{
    private static readonly DateTime Time = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567);

    private readonly DatasetFolder _folder = new();
    private readonly string _version;

    public CheckFileTests() => _version = _folder.Folder(@"set\V1");

    public void Dispose() => _folder.Dispose();

    private string FilePath => Path.Combine(_version, CheckFile.FileName);

    private static CheckRecord Full { get; } = new(
        new CheckSettings(LoraKind.Style, TrainingModel.Sdxl, "mychar"),
        new Dictionary<string, PictureMeasure>
        {
            ["ä.png"] = new(12, Time, MeasureState.Measured, 1024, 768, 0.4321, 1.0123, null, -3.5, 7.25, false),
            ["b.jpg"] = new(13, Time, MeasureState.Unreadable, 0, 0, null, 1, 85, 0, 0, true)
        },
        [new SamePair("ä.png", "b.jpg", SameHow.Mirrored)], IsComplete: true, new HashSet<string> { "0123456789abcdef" },
        [new CheckedOnce(Time, 89, 0, 3, 1), new CheckedOnce(Time.AddDays(1), null, 1, 0, 0)]);

    [Fact]
    public void EverythingComesBack()
    {
        CheckFile.Change(_version, _ => Full).Should().BeSameAs(Full);

        CheckFile.Read(_version).Should().BeEquivalentTo(new CheckRead(Full, null));
        _folder.Names(@"set\V1").Should().Equal(CheckFile.FileName);
    }

    [Fact]
    public void NoFile_IsNothingKnown_AndReadingMakesNone()
    {
        CheckFile.Read(_version).Should().BeEquivalentTo(new CheckRead(CheckRecord.Empty, null));
        CheckRecord.Empty.Last.Should().BeNull();
        CheckRecord.Empty.Settings.Should().Be(CheckSettings.Default);
        _folder.Names(@"set\V1").Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void WhetherTheClothesBelongToIt_IsKept_AndNoAnswerIsNone(bool? belongs)
    {
        var answer = belongs is { } said ? new ClothingAnswer(said, "red_jacket") : null;
        CheckFile.Change(_version, r => r with { IsComplete = true, Settings = r.Settings with { Clothing = answer } });

        CheckFile.Read(_version).Record.Settings.Clothing.Should().Be(answer);
        var file = Path.Combine(_version, CheckFile.FileName);
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"clothing\": true", "\"clothing\": \"perhaps\""));
        CheckFile.Read(_version).Record.Settings.Clothing.Should().Be(belongs == true ? null : answer);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mychar")]
    public void AnUndecidedTrigger_IsNotNoTrigger(string? trigger)
    {
        CheckFile.Change(_version, r => r with { Settings = r.Settings with { Trigger = trigger } });

        CheckFile.Read(_version).Record.Settings.Should().Be(new CheckSettings(null, TrainingModel.Newer, trigger));
    }

    [Fact]
    public void TheHistory_KeepsTheNewest20()
    {
        CheckFile.Change(_version, r => r with { History = [.. Enumerable.Range(0, 25).Select(i => new CheckedOnce(Time.AddDays(i), i, 0, 0, 0))] });

        var read = CheckFile.Read(_version).Record;
        read.History.Select(h => h.Number).Should().Equal(Enumerable.Range(5, 20).Select(i => (int?)i));
        read.Last!.Number.Should().Be(24);
    }

    [Theory]
    [InlineData("{ half")]
    [InlineData("[]")]
    [InlineData("")]
    public void ADamagedFile_IsSetAside_WithTheNextChange(string text)
    {
        File.WriteAllText(FilePath, text);

        var read = CheckFile.Read(_version);
        read.Record.Should().BeEquivalentTo(CheckRecord.Empty);
        read.Problem.Should().NotBeNullOrEmpty();
        _folder.Names(@"set\V1").Should().Equal(CheckFile.FileName);

        CheckFile.Change(_version, _ => Full);
        File.ReadAllText(FilePath + ".bad").Should().Be(text);
        CheckFile.Read(_version).Problem.Should().BeNull();
    }

    [Fact]
    public void AFileOfANewerStudio_IsNeverReplaced()
    {
        File.WriteAllText(FilePath, """{ "version": 2, "pictures": "something else" }""");

        CheckFile.Read(_version).Problem.Should().Contain("newer");
        var change = () => CheckFile.Change(_version, _ => Full);

        change.Should().Throw<DatasetFileException>().WithMessage("*newer*");
        File.ReadAllText(FilePath).Should().Contain("something else");
    }

    [Fact]
    public void AFileInUse_IsNeverReplaced()
    {
        CheckFile.Change(_version, _ => Full);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            CheckFile.Read(_version).Problem.Should().NotBeNullOrEmpty();
            var change = () => CheckFile.Change(_version, _ => CheckRecord.Empty);
            change.Should().Throw<DatasetFileException>();
        }

        CheckFile.Read(_version).Record.Should().BeEquivalentTo(Full);
    }

    // Five tries with 60 ms between them. Only a lower limit is asked for: a slow PC takes longer, never less.
    [Fact]
    public void AFileInUse_IsTriedAgainBeforeItIsGivenUp()
    {
        CheckFile.Change(_version, _ => Full);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            FluentActions.Invoking(() => CheckFile.Change(_version, r => r with { IsComplete = false })).Should().Throw<DatasetFileException>();
        }

        watch.ElapsedMilliseconds.Should().BeGreaterThan(150);
        CheckFile.Change(_version, r => r with { IsComplete = false }).Should().BeEquivalentTo(Full with { IsComplete = false });
    }

    // A drive that drops out says the same of its folders as one that never had them.
    [Fact]
    public void AFolderThatIsNotThere_IsNoFileThatIsEmpty() => CheckFile.Read(_folder.PathOf("set", "V7")).IsUnread.Should().BeTrue();

    // The file was in use when a stopped run ended. What the run did not get to is known from the one before.
    [Fact]
    public void AStoppedResult_TakesNothingAway()
    {
        PictureMeasure a = new(1, Time, MeasureState.Measured, 10, 10, 1, 1, null, 0, 0, false), b = a with { Length = 2 }, c = a with { Length = 3 }, other = a with { Length = 9 };
        var kept = CheckRecord.Empty with
        {
            Pictures = new Dictionary<string, PictureMeasure> { ["a"] = a, ["b"] = b, ["c"] = c }, IsComplete = true, History = [new CheckedOnce(Time, 1, 0, 0, 0)],
            Pairs = [new SamePair("a", "b", SameHow.File), new SamePair("b", "c", SameHow.File)]
        };
        var stopped = CheckRecord.Empty with { Pictures = new Dictionary<string, PictureMeasure> { ["c"] = other }, History = [new CheckedOnce(Time.AddDays(1), 1, 0, 0, 0)] };

        var after = stopped.Into(kept);

        after.Pictures.Should().BeEquivalentTo(new Dictionary<string, PictureMeasure> { ["a"] = a, ["b"] = b, ["c"] = other });
        after.Pairs.Should().Equal(new SamePair("a", "b", SameHow.File));
        after.IsComplete.Should().BeFalse();
    }

    // The tagger ends a minute after the quick part (#141): it is the same check, with its numbers counted again.
    [Fact]
    public void ALineOfTheSameTime_IsReplaced_AndNoOtherIsAdded()
    {
        CheckedOnce first = new(Time, 90, 0, 1, 0), last = new(Time.AddDays(1), 100, 0, 0, 0), again = last with { Number = 83, Looks = 3 };
        var record = CheckRecord.Empty with { History = [first, last] };

        record.WithLine(again).History.Should().Equal(first, again);
        record.WithLine(last).Should().BeSameAs(record);
        record.WithLine(again with { AtUtc = Time.AddDays(2) }).Should().BeSameAs(record);
    }

    [Fact]
    public void AFolderThatIsGone_IsNotMadeAgain()
    {
        var gone = _folder.PathOf("set", "V7");

        var change = () => CheckFile.Change(gone, _ => Full);
        change.Should().Throw<DatasetFileException>();
        Directory.Exists(gone).Should().BeFalse();
        CheckFile.Read(gone).Record.Should().BeEquivalentTo(CheckRecord.Empty);
    }

    [Fact]
    public async Task ChangesAtTheSameTime_AllArrive()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() =>
            CheckFile.Change(i % 2 == 0 ? _version : _version + "\\", r => r with { Fine = new HashSet<string>(r.Fine) { $"{i}" } }))));

        CheckFile.Read(_version).Record.Fine.Should().HaveCount(20);
    }

    [Fact]
    public void WhatOneFieldHoldsWrong_CostsThatFieldAlone()
    {
        CheckFile.Change(_version, _ => Full);
        var json = JsonNode.Parse(File.ReadAllText(FilePath))!;
        json["settings"]!["model"] = "Sd9";
        json["pictures"]!["b.jpg"]!["width"] = "wide";
        json["pairs"]!.AsArray().Add(JsonNode.Parse("""{ "a": "ä.png" }"""));
        json["later"] = true;
        File.WriteAllText(FilePath, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        var read = CheckFile.Read(_version);
        read.Problem.Should().BeNull();
        read.Record.Settings.Should().Be(new CheckSettings(LoraKind.Style, TrainingModel.Newer, "mychar"));
        read.Record.Pictures.Keys.Should().Equal("ä.png");
        read.Record.Pairs.Should().Equal(Full.Pairs);
        read.Record.History.Should().Equal(Full.History);
    }

    [Fact]
    public void WhatChangesNothing_WritesNothing()
    {
        CheckFile.Change(_version, r => r);
        _folder.Names(@"set\V1").Should().BeEmpty();
    }
}
