using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Training;

/// <summary>What AI-Toolkit has saved of a training: its names, as its own code writes them.</summary>
public sealed class TrainingOutputTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("studio-output-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Saved(params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }
    }

    private TrainingOutput Read(string name = "bot_V1", bool? isPair = null) => TrainingOutput.Read(_folder, name, isPair);

    private void Last(int step, string name = "bot_V1") => File.WriteAllBytes(Path.Combine(_folder, name + ".safetensors"), LoraCopyTests.Safetensors(metadata: $$"""{"training_info":"{\"step\": {{step}}, \"epoch\": 3}"}"""));

    private static string[] Names(SavedStep step) => [.. step.Files.Select(f => Path.GetFileName(f)!)];

    [Fact]
    public void Steps_AreInTheOrderOfTheirNumbers_AndTheLastOneHasNone()
    {
        Saved("bot_V1.safetensors", "bot_V1_000002500.safetensors", "bot_V1_000000250.safetensors", "optimizer.pt", "config.yaml", "loss_log.db");

        var output = Read();

        output.Problem.Should().BeNull();
        output.Steps.Select(s => s.Step).Should().Equal(250, 2500, null);
        Names(output.Steps[2]).Should().Equal("bot_V1.safetensors");
    }

    // Wan 2.2 14B: two files, and either is of no use without the other.
    [Fact]
    public void APair_IsOneStep_AndHalfOfOneIsNone()
    {
        Saved("bot_V1_000000250_high_noise.safetensors", "bot_V1_000000250_low_noise.safetensors", "bot_V1_000000500_high_noise.safetensors", "bot_V1_low_noise.safetensors", "bot_V1_high_noise.safetensors");

        var steps = Read().Steps;

        steps.Select(s => s.Step).Should().Equal(250, null);
        Names(steps[0]).Should().Equal("bot_V1_000000250_high_noise.safetensors", "bot_V1_000000250_low_noise.safetensors");
    }

    // Both can be trained alone.
    [Theory]
    [InlineData("high")]
    [InlineData("low")]
    public void ATrainingOfOneHalf_HasOneFile(string half)
    {
        Saved($"bot_V1_000000250_{half}_noise.safetensors", $"bot_V1_{half}_noise.safetensors");

        Read(isPair: false).Steps.Select(s => s.Files.Count).Should().Equal(1, 1);
        Read(isPair: null).Steps.Should().HaveCount(2, "there is no other half anywhere");
        var both = Read(isPair: true);
        both.Steps.Should().BeEmpty();
        (both.Problem, both.IsUnread).Should().Be(("AI-Toolkit saves two files for each step of this model, and only one of them is there yet. Look again in a moment.", false));
    }

    // Nobody knows the job any more, but the other steps have both.
    [Fact]
    public void HalfAStep_AmongWholeOnes_IsNone()
    {
        Saved("bot_V1_000000250_high_noise.safetensors", "bot_V1_000000250_low_noise.safetensors", "bot_V1_000000500_low_noise.safetensors");

        var output = Read();

        (output.Steps.Single().Step, output.Problem).Should().Be((250, null));
    }

    // Its name does not say it, but the file itself does. A training may have gone on since then.
    [Fact]
    public void TheLastFile_SaysItsStepInItsHeader()
    {
        Saved("bot_V1_000000250.safetensors", "bot_V1_000003250.safetensors", @"samples\1735600000000__000003000_0.jpg", @"samples\1735600000001__000003250_0.jpg");
        Last(3000);

        var steps = Read().Steps;

        steps.Select(s => s.Step).Should().Equal(250, 3000, 3250);
        steps[1].Pictures.Single().Path.Should().Contain("000003000");
    }

    [Fact]
    public void TheLastFile_OfAStepThatIsThereWithItsNumber_IsNoSecondOne()
    {
        Saved("bot_V1_000003000.safetensors");
        Last(3000);

        Names(Read().Steps.Should().ContainSingle().Subject).Should().Equal("bot_V1_000003000.safetensors");
    }

    [Theory]
    [InlineData("""{"training_info":"no json"}""")]
    [InlineData("""{"training_info":"{\"step\":\"x\"}"}""")]
    [InlineData("""{"training_info":"[]"}""")]
    [InlineData("""{"training_info":7}""")]
    [InlineData("""{"training_info":"{\"step\":-1}"}""")]
    [InlineData("7")]
    [InlineData("{}")]
    public void AHeaderThatDoesNotSay_LeavesTheLastOneWithoutANumber(string metadata)
    {
        File.WriteAllBytes(Path.Combine(_folder, "bot_V1.safetensors"), LoraCopyTests.Safetensors(metadata: metadata));

        Read().Steps.Single().Step.Should().BeNull();
    }

    [Fact]
    public void ANamedLora_IsFound()
    {
        Saved("bot_V1_LoRA_000000250.safetensors", "bot_V1_LoRA.safetensors");

        Read().Steps.Select(s => s.Step).Should().Equal(250, null);
    }

    [Theory]
    [InlineData("other.safetensors")]
    [InlineData("bot_V12.safetensors")]
    [InlineData("bot_V1_2.safetensors")]
    [InlineData("bot_V1_2_000000250.safetensors")]
    [InlineData("bot_V1_000000250.safetensors.tmp")]
    [InlineData("bot_V1_cn_000000250.safetensors")]
    [InlineData("bot_V1_000000250_t2i.safetensors")]
    [InlineData(@"sub\bot_V1.safetensors")]
    public void WhatIsNotThisTrainingsLora_IsLeftOut(string name)
    {
        Saved(name);

        var output = Read();

        (output.Steps.Count, output.Problem).Should().Be((0, null));
    }

    [Fact]
    public void TestPictures_BelongToTheirStep_InTheOrderOfThePrompts()
    {
        Saved("bot_V1_000000250.safetensors", "bot_V1.safetensors",
            @"samples\1735600000000__000000250_1.jpg", @"samples\1735600000001__000000250_0.jpg", @"samples\1735600000001__000000250_10.jpg", @"samples\1735600000002__000000250_2.wav",
            @"samples\1735600000900__000000500_0.jpg", @"samples\1735600000900__000000500_1.webp", @"samples\1735500000000__000000000_0.jpg", @"samples\holiday.jpg", @"samples\1735600000001__000000250_0.txt");

        var steps = Read().Steps;

        steps[0].Pictures.Select(p => (p.Prompt, Path.GetFileName(p.Path))).Should().Equal((0, "1735600000001__000000250_0.jpg"), (1, "1735600000000__000000250_1.jpg"), (10, "1735600000001__000000250_10.jpg"));
        steps[1].Pictures.Select(p => p.Prompt).Should().Equal([0, 1], "the last file is of the last step there are pictures of");
    }

    // A training that was stopped and went on makes the pictures of a step again.
    [Fact]
    public void OfTwoPicturesOfOnePrompt_TheNewerCounts()
    {
        Saved("bot_V1_000000250.safetensors", @"samples\1735600000000__000000250_0.jpg", @"samples\1735609999999__000000250_0.jpg");

        Read().Steps[0].Pictures.Single().Path.Should().EndWith("1735609999999__000000250_0.jpg");
    }

    // The last file has no number, so its pictures are only a guess, and one of an older step would be a wrong one.
    [Fact]
    public void TheLastFile_GetsNoPictures_WhenTheNewestOnesAreOfASavedStep()
    {
        Saved("bot_V1_000000250.safetensors", "bot_V1_000000500.safetensors", "bot_V1.safetensors", @"samples\1735600000000__000000250_0.jpg");

        Read().Steps.Select(s => s.Pictures.Count).Should().Equal(1, 0, 0);
    }

    // AI-Toolkit deletes older files and keeps the pictures.
    [Fact]
    public void EveryStepWithPictures_IsThere_WithItsFileWhenThereIsOne()
    {
        Saved("bot_V1_000000500.safetensors", "bot_V1.safetensors", @"samples\1__000000500_1.jpg", @"samples\1__000000500_0.jpg", @"samples\1__000000000_0.jpg", @"samples\1__000000250_0.jpg", @"samples\1__000000750_0.jpg");

        var output = Read();

        output.Tests.Select(t => (t.Step, t.Pictures.Count, t.Saved?.Step, HasFile: t.Saved is not null)).Should().Equal((0, 1, null, false), (250, 1, null, false), (500, 2, 500, true), (750, 1, null, true));
        output.Tests[3].Saved.Should().BeSameAs(output.Steps[1], "the last file is of the newest pictures");
    }

    // While the second file is written there is no step yet, and the pictures of it are.
    [Fact]
    public void Pictures_AreThere_WhateverTheFilesSay()
    {
        Saved("bot_V1_000000250_high_noise.safetensors", @"samples\1__000000250_0.jpg");

        var output = Read(isPair: true);

        (output.Steps.Count, output.Problem is null, output.Tests.Single().Step, output.Tests.Single().Saved).Should().Be((0, false, 250, null));
    }

    [Fact]
    public void AFolderThatIsNotThere_HasNothingSaved_AndOneThatCannotBeRead_SaysSo()
    {
        TrainingOutput.Read(Path.Combine(_folder, "none"), "none").Should().BeEquivalentTo(new { Steps = Array.Empty<SavedStep>(), Problem = (string?)null });

        // A drive that is away has saved nothing that anybody could know of.
        var free = Enumerable.Range('D', 23).Select(c => $@"{(char)c}:\").First(d => !Directory.Exists(d));
        TrainingOutput.Read(free + "x", "x").Problem.Should().Contain(free);
        TrainingOutput.Read(free + "x", "x").IsUnread.Should().BeTrue();
        TrainingOutput.Read("\0", "x").Problem.Should().NotBeNullOrEmpty();
    }
}
