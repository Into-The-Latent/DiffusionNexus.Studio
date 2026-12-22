using System.Diagnostics;
using DiffusionNexus.Studio.Downloads.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>Review round 2 of #78: whoever asks for a file's generation data gets an answer in time, whatever the file is made of.</summary>
public sealed class TimedReadsTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100), Long = TimeSpan.FromSeconds(20);

    private static readonly GenerationRead Answer = new(new ImageRecipeData { Prompt = "a fox" }, null, GenerationReadState.Read, null);

    private static async Task Until(Func<bool> condition)
    {
        for (var until = DateTime.UtcNow.AddSeconds(10); !condition(); await Task.Delay(5)) DateTime.UtcNow.Should().BeBefore(until);
    }

    [Fact]
    public void AnAnswerInTime_IsTheAnswer() => new TimedReads(4).Run(() => Answer, Long).Should().BeSameAs(Answer);

    [Fact]
    public async Task ReadsThatTakeTooLong_AreGivenUp_AndTheFifthIsNotStarted_UntilOneEnds()
    {
        var timed = new TimedReads(4);
        var ends = Enumerable.Range(0, 4).Select(_ => new ManualResetEventSlim()).ToList();
        var watch = Stopwatch.StartNew();
        foreach (var end in ends)
        {
            var read = timed.Run(() =>
            {
                end.Wait(Long);
                return Answer;
            }, Short);
            (read.State, read.IsFileFault).Should().Be((GenerationReadState.TookTooLong, false));
            read.Error.Should().NotBeNullOrWhiteSpace();
        }

        watch.Elapsed.Should().BeLessThan(Long);
        timed.GivenUp.Should().Be(4);

        var isStarted = false;
        GenerationRead Fifth() => timed.Run(() =>
        {
            isStarted = true;
            return Answer;
        }, Long);
        var refused = Fifth();
        (refused.State, refused.IsFileFault, isStarted).Should().Be((GenerationReadState.NotReadable, false, false));

        ends[2].Set();
        await Until(() => timed.GivenUp == 3);
        Fifth().Should().BeSameAs(Answer);
        isStarted.Should().BeTrue();

        ends.ForEach(e => e.Set());
        await Until(() => timed.GivenUp == 0);
    }

    // While every core is busy a thread of the lowest priority gets no time for seconds: an ordinary picture would take too long.
    [Fact]
    public async Task ARead_HasTheUsualPriority_AsLongAsSomebodyWaits_AndTheLowestAfterThat()
    {
        var timed = new TimedReads(4);
        using var end = new ManualResetEventSlim();
        Thread? thread = null;
        var before = ThreadPriority.Highest;

        timed.Run(() =>
        {
            thread = Thread.CurrentThread;
            before = thread.Priority;
            end.Wait(Long);
            return Answer;
        }, Short);

        (before, thread!.Priority, thread.IsBackground).Should().Be((ThreadPriority.Normal, ThreadPriority.Lowest, true));
        end.Set();
        await Until(() => timed.GivenUp == 0);
    }

    [Fact]
    public void WorkThatThrows_IsAnAnswerToo()
    {
        var read = new TimedReads(4).Run(() => throw new InvalidOperationException("odd"), Long);

        (read.State, read.Error).Should().Be((GenerationReadState.NotReadable, "odd"));
    }

    [Fact]
    public void AFileReadWithALimit_GivesTheSameAnswer()
    {
        var path = Path.Combine(Path.GetTempPath(), $"timed_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, RecipeTestFiles.PngWithText(("parameters", "a cat\nSteps: 20")));
        try
        {
            GenerationDataReader.Read(path, Long).Data.Should().BeEquivalentTo(GenerationDataReader.Read(path).Data);
            GenerationDataReader.Read(path + ".gone", Long).IsFileFault.Should().BeTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }
}
