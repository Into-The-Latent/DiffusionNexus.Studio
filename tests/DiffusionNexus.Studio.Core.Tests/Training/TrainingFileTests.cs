using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Tests.Support;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Training;

/// <summary>Which trainings a version was given to, in its own folder (#147).</summary>
public sealed class TrainingFileTests : IDisposable
{
    private static readonly DateTime Time = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567);

    private readonly DatasetFolder _folder = new();
    private readonly string _version;

    public TrainingFileTests() => _version = _folder.Folder(@"set\V1");

    public void Dispose() => _folder.Dispose();

    private string FilePath => Path.Combine(_version, TrainingFile.FileName);

    private static StartedTraining Made(string id) => new(id, $"Söt {id}", Time, "my template", $@"C:\tk\output\Söt {id}");

    [Fact]
    public void WhatWasStarted_ComesBack_OldestFirst()
    {
        TrainingFile.Add(_version, Made("1"));
        TrainingFile.Add(_version, Made("2"));

        var read = TrainingFile.Read(_version);
        read.Trainings.Should().Equal(Made("1"), Made("2"));
        (read.Problem, read.IsUnread).Should().Be((null, false));
        _folder.Names(@"set\V1").Should().Equal(TrainingFile.FileName);
    }

    // Half a character in a name (review round 1).
    [Fact]
    public void ATextThatIsNone_IsADamagedFile()
    {
        File.WriteAllText(FilePath, """{ "version": 1, "trainings": [ { "id": "1", "name": "a \ud83d", "started": "2026-01-02T03:04:05Z", "template": "t", "folder": "f" } ] }""");

        TrainingFile.Read(_version).Problem.Should().Contain("damaged");
    }

    [Fact]
    public void Removing_TakesThatOneAlone()
    {
        TrainingFile.Add(_version, Made("1"));
        TrainingFile.Add(_version, Made("2"));

        TrainingFile.Remove(_version, "1").Should().Equal(Made("2"));
        TrainingFile.Remove(_version, "not there").Should().Equal(Made("2"));

        TrainingFile.Read(_version).Trainings.Should().Equal(Made("2"));
    }

    // Which steps are in the LoRA folder by now.
    [Fact]
    public void WhatWasTakenHome_IsKeptWithItsTraining()
    {
        TrainingFile.Add(_version, Made("1"));
        TrainingFile.Add(_version, Made("2"));
        var (first, last) = (new AddedLora(2500, @"D:\loras\a.safetensors"), new AddedLora(null, @"D:\loras\b.safetensors"));

        TrainingFile.NoteAdded(_version, "1", first);
        TrainingFile.NoteAdded(_version, "1", last);
        TrainingFile.NoteAdded(_version, "1", first with { File = @"d:\LORAS\a.safetensors" });
        TrainingFile.NoteAdded(_version, "not there", first);

        var read = TrainingFile.Read(_version).Trainings;
        read[0].Added.Should().Equal(first, last);
        read[1].Should().Be(Made("2"));
    }

    [Fact]
    public void ThatTheEndWasSeen_IsKeptWithItsTraining()
    {
        TrainingFile.Add(_version, Made("1"));
        TrainingFile.Add(_version, Made("2"));

        TrainingFile.NoteSeen(_version, "2").Should().Equal(TrainingFile.Read(_version).Trainings);
        TrainingFile.NoteSeen(_version, "none");
        TrainingFile.NoteAdded(_version, "2", new AddedLora(250, @"D:\loras\r.safetensors"));

        TrainingFile.Read(_version).Trainings.Select(t => t.EndWasSeen).Should().Equal(false, true);
    }

    [Fact]
    public void Reading_MakesNoFile()
    {
        TrainingFile.Read(_version).Trainings.Should().BeEmpty();
        TrainingFile.Remove(_version, "1").Should().BeEmpty();
        _folder.Names(@"set\V1").Should().BeEmpty();
    }

    [Theory]
    [InlineData("{ half")]
    [InlineData("[]")]
    [InlineData("""{ "version": 1, "trainings": [], "trainings": [] }""")]
    public void ADamagedFile_IsSetAside_WithTheNextTraining(string text)
    {
        File.WriteAllText(FilePath, text);
        var read = TrainingFile.Read(_version);
        read.Trainings.Should().BeEmpty();
        read.Problem.Should().NotBeNull();
        read.IsUnread.Should().BeFalse();

        TrainingFile.Add(_version, Made("1"));

        TrainingFile.Read(_version).Trainings.Should().Equal(Made("1"));
        File.ReadAllText(FilePath + ".bad").Should().Be(text);
    }

    [Fact]
    public void AnEntryThatSaysNothing_CostsThatOneAlone()
    {
        TrainingFile.Add(_version, Made("1"));
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"trainings\": [", "\"trainings\": [ 5, { \"name\": \"no id\" },"));

        TrainingFile.Read(_version).Trainings.Should().Equal(Made("1"));
    }

    [Fact]
    public void ANewerStudiosFile_IsNeverReplaced()
    {
        const string newer = """{ "version": 2, "trainings": "something else" }""";
        File.WriteAllText(FilePath, newer);

        TrainingFile.Read(_version).IsUnread.Should().BeTrue();
        FluentActions.Invoking(() => TrainingFile.Add(_version, Made("1"))).Should().Throw<DatasetFileException>();

        File.ReadAllText(FilePath).Should().Be(newer);
    }

    [Fact]
    public void AFileInUse_IsNotEmpty()
    {
        TrainingFile.Add(_version, Made("1"));

        using (File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            TrainingFile.Read(_version).IsUnread.Should().BeTrue();
            FluentActions.Invoking(() => TrainingFile.Add(_version, Made("2"))).Should().Throw<DatasetFileException>();
        }

        TrainingFile.Read(_version).Trainings.Should().Equal(Made("1"));
    }

    [Fact]
    public async Task ManyAtOnce_LoseNothing()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => TrainingFile.Add(_version, Made($"{i}")))));

        TrainingFile.Read(_version).Trainings.Should().HaveCount(20);
    }
}
