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
    public void AnAnswerInTime_IsTheAnswer() => new TimedReads(4).Run(() => Answer, Long, NeverLate).Should().BeSameAs(Answer);

    private static void NeverLate(GenerationRead read) => throw new InvalidOperationException("Nobody gave this read up.");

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
            }, Short, _ => { });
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
        }, Long, NeverLate);
        var refused = Fifth();
        (refused.State, refused.IsFileFault, isStarted).Should().Be((GenerationReadState.NotReadable, false, false));

        ends[2].Set();
        await Until(() => timed.GivenUp == 3);
        Fifth().Should().BeSameAs(Answer);
        isStarted.Should().BeTrue();

        ends.ForEach(e => e.Set());
        await Until(() => timed.GivenUp == 0);
    }

    // Review round 3: at a lower priority the thread gets no time while the other cores are busy, and the garbage collector, which stops
    // every thread of the app, waited for it: the window stood still for up to 21 s.
    [Fact]
    public async Task ARead_KeepsTheUsualPriority_AlsoWhenItIsGivenUp()
    {
        var timed = new TimedReads(4);
        using var end = new ManualResetEventSlim();
        Thread? thread = null;
        var (before, atTheEnd) = (ThreadPriority.Highest, ThreadPriority.Highest);

        timed.Run(() =>
        {
            thread = Thread.CurrentThread;
            before = thread.Priority;
            end.Wait(Long);
            atTheEnd = thread.Priority;
            return Answer;
        }, Short, _ => { });

        (before, thread!.Priority, thread.IsBackground).Should().Be((ThreadPriority.Normal, ThreadPriority.Normal, true));
        end.Set();
        await Until(() => timed.GivenUp == 0);
        atTheEnd.Should().Be(ThreadPriority.Normal);
    }

    [Fact]
    public void TheAnswerOfAReadThatWasGivenUp_ComesLate_Once()
    {
        var timed = new TimedReads(4);
        using var end = new ManualResetEventSlim();
        var late = new System.Collections.Concurrent.ConcurrentQueue<GenerationRead>();
        Thread? thread = null;

        var read = timed.Run(() =>
        {
            thread = Thread.CurrentThread;
            end.Wait(Long);
            return Answer;
        }, Short, late.Enqueue);
        read.State.Should().Be(GenerationReadState.TookTooLong);
        late.Should().BeEmpty();

        end.Set();
        thread!.Join(Long).Should().BeTrue();
        late.Should().ContainSingle().Which.Should().BeSameAs(Answer);
        timed.GivenUp.Should().Be(0);

        // Work that fails late, and somebody who throws at the answer: neither ends the process.
        end.Reset();
        timed.Run(() =>
        {
            thread = Thread.CurrentThread;
            end.Wait(Long);
            throw new InvalidOperationException("odd");
        }, Short, answer =>
        {
            late.Enqueue(answer);
            throw new InvalidOperationException("The window has gone.");
        });
        end.Set();
        thread!.Join(Long).Should().BeTrue();
        late.Should().HaveCount(2);
        (late.Last().State, late.Last().Error).Should().Be((GenerationReadState.NotReadable, "odd"));
    }

    // Whoever takes the answer may wait for somebody who asks here: under the lock of this class the two would wait for each other.
    [Fact]
    public void WhoeverTakesALateAnswer_IsNotUnderTheLock()
    {
        var timed = new TimedReads(4);
        using var end = new ManualResetEventSlim();
        Thread? thread = null;
        var isAnswered = false;
        timed.Run(() =>
        {
            thread = Thread.CurrentThread;
            end.Wait(Long);
            return Answer;
        }, Short, _ =>
        {
            var other = new Thread(() => timed.Run(() => Answer, Long, NeverLate)) { IsBackground = true };
            other.Start();
            isAnswered = other.Join(TimeSpan.FromSeconds(5));
        });

        end.Set();

        thread!.Join(Long).Should().BeTrue();
        isAnswered.Should().BeTrue();
    }

    // Review round 3: without the second look each lost race would have taken one of the four places for good.
    [Fact]
    public void AReadThatEnds_WhileItIsBeingGivenUp_IsAnAnswerInTime()
    {
        var timed = new TimedReads(4);
        using var end = new ManualResetEventSlim();
        Thread? thread = null;
        timed.BeforeGivingUp = () =>
        {
            end.Set();
            thread!.Join(Long).Should().BeTrue();
        };

        var read = timed.Run(() =>
        {
            thread = Thread.CurrentThread;
            end.Wait(Long);
            return Answer;
        }, Short, NeverLate);

        read.Should().BeSameAs(Answer);
        timed.GivenUp.Should().Be(0);
    }

    [Fact]
    public void WorkThatThrows_IsAnAnswerToo()
    {
        var read = new TimedReads(4).Run(() => throw new InvalidOperationException("odd"), Long, NeverLate);

        (read.State, read.Error).Should().Be((GenerationReadState.NotReadable, "odd"));
    }

    [Fact]
    public void AFileReadWithALimit_GivesTheSameAnswer()
    {
        var path = Path.Combine(Path.GetTempPath(), $"timed_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, RecipeTestFiles.PngWithText(("parameters", "a cat\nSteps: 20")));
        try
        {
            GenerationDataReader.Read(path, Long, NeverLate).Data.Should().BeEquivalentTo(GenerationDataReader.Read(path).Data);
            GenerationDataReader.Read(path + ".gone", Long, NeverLate).IsFileFault.Should().BeTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }
}
