using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Captions;

/// <summary>"Try it on this one", and the question before a run on a card that is nearly full.</summary>
public sealed class CaptionTryTests : IDisposable
{
    private const long Gigabyte = 1L << 30;
    private readonly CaptionBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task A_try_says_the_text_as_it_would_be_saved_and_saves_nothing()
    {
        var picture = _bench.Picture("a.png", "old");

        var text = await TryAsync(picture, CaptionBench.Wish with { Trigger = "progress_bar" });

        text.Should().Be("progress_bar, Text 1.");
        _bench.Caption("a.png").Should().Be("old");
        (_bench.Writer.Current, _bench.Writer.IsRunning).Should().Be((null, false));
        Directory.GetFiles(_bench.Input).Should().BeEmpty();
        var line = _bench.Log.Line("Trying a caption on one picture: done in * (3 words)");
        (line.Level, line.Detail).Should().Be((LineLevel.Info, "a.png\nprogress_bar, Text 1."));
    }

    [Fact]
    public async Task The_model_stays_for_the_next_try_until_the_dialog_is_closed()
    {
        await TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);
        _bench.Unloads.Should().Be(0);

        _bench.Writer.DoneTrying();
        await _bench.Pass(() => _bench.Unloads == 1, "the card's memory");

        _bench.Writer.DoneTrying();
        await _bench.Pass(() => _bench.Process.Works == 0, "the end");
        _bench.Unloads.Should().Be(1);
    }

    [Fact]
    public async Task One_that_does_not_work_says_so()
    {
        _bench.Answer = _ => new ComfyAnswer(null, "CUDA error");

        var trying = () => TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);

        (await trying.Should().ThrowAsync<CaptionException>()).WithMessage("The engine wrote no caption for it.");
        _bench.Log.Line("Trying a caption on one picture: failed after *").Detail.Should().Contain("CUDA error");
    }

    [Fact]
    public async Task An_engine_that_does_not_start_says_why()
    {
        _bench.Process.Fails = "The engine did not start: it ended by itself.";

        var trying = () => TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);

        (await trying.Should().ThrowAsync<CaptionException>()).WithMessage(_bench.Process.Fails);
        _bench.Log.Log.Lines.Should().NotContain(l => l.Level == LineLevel.Error);
    }

    [Fact]
    public async Task While_captions_are_written_there_is_no_try()
    {
        _bench.Answer = _ => null;
        _bench.Writer.Start(_bench.Order(_bench.Picture("a.png")));

        var trying = () => TryAsync(_bench.Picture("b.png"), CaptionBench.Wish);

        (await trying.Should().ThrowAsync<CaptionException>()).WithMessage("Studio is writing captions now. Try it when it is done.");
        _bench.Answer = _ => new ComfyAnswer("Text.", null);
        await _bench.EndedAsync();
    }

    [Fact]
    public async Task A_run_ends_a_try_that_is_under_way()
    {
        _bench.Answer = n => n > 1 ? new ComfyAnswer("Text.", null) : _bench.Process.Comfy.Interrupted.Count > 0 ? new ComfyAnswer(null, "It was interrupted.") : null;
        var trying = _bench.Writer.TryAsync(_bench.Picture("a.png"), CaptionBench.Wish, default);
        await _bench.Pass(() => _bench.Jobs.Count == 1, "the try");

        var run = await _bench.RunAsync(_bench.Picture("b.png"));

        await FluentActions.Awaiting(() => trying).Should().ThrowAsync<OperationCanceledException>();
        (run.End, _bench.Caption("b.png")).Should().Be((CaptionRunEnd.Done, "Text."));
        _bench.Process.Starts.Should().Be(1);
    }

    [Fact]
    public async Task A_card_with_too_little_memory_is_asked_about()
    {
        // The two files of the test and 1.5 GB.
        _bench.Memory.Answer = new CardMemory(Gigabyte, [new MemoryUser("UnrealEditor", 14 * Gigabyte)]);

        var full = await _bench.Writer.TooFullAsync();

        full!.NeededBytes.Should().Be(1100 + 3 * Gigabyte / 2);
        full.Memory.Should().Be(_bench.Memory.Answer);
        var line = _bench.Log.Line("The graphics card is nearly full (1.0 GB free, about 1.5 GB needed)");
        line.Level.Should().Be(LineLevel.Warning);
        line.Detail.Should().Contain("UnrealEditor").And.Contain("14.0 GB");
    }

    [Fact]
    public async Task Enough_is_no_question_and_nobody_knows_is_none_either()
    {
        _bench.Memory.Answer = new CardMemory(2 * Gigabyte, []);
        (await _bench.Writer.TooFullAsync()).Should().BeNull();

        _bench.Memory.Answer = null;
        (await _bench.Writer.TooFullAsync()).Should().BeNull();
        _bench.Log.Line("Nobody knows how much memory of the graphics card is free").Level.Should().Be(LineLevel.Info);
    }

    // ComfyUI takes half a gigabyte for itself as soon as it is on. That is a part of what is needed, not a part of what is missing.
    [Fact]
    public async Task What_the_engine_itself_holds_already_is_not_needed_again()
    {
        _bench.Memory.Answer = new CardMemory(Gigabyte, []) { EngineBytes = Gigabyte / 2 + 1100 };
        (await _bench.Writer.TooFullAsync()).Should().BeNull();

        _bench.Memory.Answer = new CardMemory(Gigabyte, []) { EngineBytes = Gigabyte / 2 };
        (await _bench.Writer.TooFullAsync())!.NeededBytes.Should().Be(Gigabyte + 1100);
    }

    [Fact]
    public async Task Write_anyway_holds()
    {
        _bench.Memory.Answer = new CardMemory(Gigabyte, []);

        _bench.Writer.WriteAnyway();

        (await _bench.Writer.TooFullAsync()).Should().BeNull();
    }

    // "Write captions" closes the dialog, and this asks for the model to be taken out: the card is about to be free.
    [Fact]
    public async Task A_model_that_is_just_leaving_the_card_is_no_reason_to_ask_either()
    {
        await TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);
        _bench.HoldsTheModel = true;
        _bench.Memory.Answer = new CardMemory(Gigabyte, []);
        _bench.Writer.DoneTrying();
        await _bench.Pass(() => _bench.Process.Comfy.Queued.Count == 2, "the model to be taken out");

        var asking = _bench.Writer.TooFullAsync();
        asking.IsCompleted.Should().BeFalse();
        _bench.Memory.Answer = new CardMemory(12 * Gigabyte, []);
        _bench.HoldsTheModel = false;
        await _bench.Pass(() => asking.IsCompleted, "the answer");

        (await asking).Should().BeNull();
    }

    [Fact]
    public async Task A_model_that_does_not_leave_the_card_keeps_nobody_waiting()
    {
        await TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);
        _bench.HoldsTheModel = true;
        _bench.Memory.Answer = new CardMemory(Gigabyte, []);
        _bench.Writer.DoneTrying();
        await _bench.Pass(() => _bench.Process.Comfy.Queued.Count == 2, "the model to be taken out");
        var since = _bench.Clock.GetUtcNow();

        var asking = _bench.Writer.TooFullAsync();
        await _bench.Pass(() => asking.IsCompleted, "the answer");

        (await asking).Should().NotBeNull();
        (_bench.Clock.GetUtcNow() - since).Should().BeLessThan(TimeSpan.FromSeconds(20));
        _bench.HoldsTheModel = false;
        await _bench.Pass(() => _bench.Process.Works == 0, "the end");
    }

    [Fact]
    public async Task A_try_that_cannot_hand_its_picture_over_says_so_and_is_an_error()
    {
        _bench.Pictures.Fails = new EngineProblemException("The pictures cannot be handed to the engine.", "The disk is full.");

        var trying = () => TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);

        (await trying.Should().ThrowAsync<CaptionException>()).WithMessage("The pictures cannot be handed to the engine.");
        var line = _bench.Log.Line("Trying a caption on one picture: failed after *");
        line.Level.Should().Be(LineLevel.Error);
        line.Detail.Should().Contain("The disk is full.");
    }

    [Fact]
    public async Task A_try_with_an_engine_that_is_gone_says_that()
    {
        Directory.Delete(_bench.Engine.Current.Folder!, true);
        _bench.Engine.OnLook = () => _bench.Engine.Current = _bench.Engine.Current with
        {
            Stage = EngineStage.FolderGone, Installed = null, Problem = "The engine's folder cannot be found.",
        };

        var trying = () => TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);

        (await trying.Should().ThrowAsync<CaptionException>()).WithMessage("The engine's folder cannot be found.");
    }

    [Fact]
    public async Task What_the_engine_holds_itself_after_a_try_is_no_reason_to_ask()
    {
        await TryAsync(_bench.Picture("a.png"), CaptionBench.Wish);
        _bench.Memory.Answer = new CardMemory(Gigabyte, []);

        (await _bench.Writer.TooFullAsync()).Should().BeNull();
    }

    private async Task<string> TryAsync(Core.Datasets.DatasetMedia picture, CaptionWish wish)
    {
        var trying = _bench.Writer.TryAsync(picture, wish, default);
        await _bench.Pass(() => trying.IsCompleted, "the try's end");
        return await trying;
    }
}
