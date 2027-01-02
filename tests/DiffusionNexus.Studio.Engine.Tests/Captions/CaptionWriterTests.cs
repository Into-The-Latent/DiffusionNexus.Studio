using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Captions;

public sealed class CaptionWriterTests : IDisposable
{
    private readonly CaptionBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Every_picture_gets_its_text_in_its_file()
    {
        var pictures = _bench.Pictures3();

        var run = await _bench.RunAsync(_bench.Order(pictures) with { Wish = new CaptionWish("Describe it.", "progress_bar", 60, "computer") });

        run.End.Should().Be(CaptionRunEnd.Done);
        run.Entries.Select(e => (e.Step, e.Text)).Should().Equal(
            (CaptionStep.Written, "progress_bar, Text 1."), (CaptionStep.Written, "progress_bar, Text 2."), (CaptionStep.Written, "progress_bar, Text 3."));
        _bench.Caption("b.png").Should().Be("progress_bar, Text 2.");
        _bench.Jobs.Should().OnlyContain(j => j.Instruction == "Describe it. Use at most 60 words." && j.WasThere);
        _bench.Jobs.Select(j => j.Picture).Should().OnlyHaveUniqueItems();
        _bench.Pictures.Copied.Should().Equal(("a.png", 1280), ("b.png", 1280), ("c.png", 1280));
        Directory.GetFiles(_bench.Input).Should().BeEmpty("the copies are deleted");
        (_bench.Process.Starts, _bench.Process.Works, _bench.Unloads).Should().Be((1, 0, 1));
    }

    // Its thoughts are cut off at the longest answer, and nothing in the text says so then.
    [Fact]
    public async Task Thoughts_that_were_cut_off_are_not_saved()
    {
        _bench.Engine.Current = _bench.Engine.Current with { Installed = _bench.Engine.Current.Installed! with { Model = _bench.Engine.Current.Installed!.Model with { Thinks = true } } };
        _bench.Answer = n => new ComfyAnswer(n == 2 ? "There is a house.</think>A house." : "Okay, the user wants a caption. There is a house, and", null);

        var run = await _bench.RunAsync(_bench.Pictures3());

        run.Entries.Select(e => e.Step).Should().Equal(CaptionStep.Failed, CaptionStep.Written, CaptionStep.Failed);
        (_bench.Caption("a.png"), _bench.Caption("b.png"), _bench.Caption("c.png")).Should().Be((null, "A house.", null));
    }

    // It did not think when it was tried out.
    [Fact]
    public async Task From_the_first_hidden_thought_on_its_end_is_asked_for()
    {
        _bench.Answer = n => new ComfyAnswer(n == 1 ? "There is a house.</think>A house." : "Okay, the user wants a caption. There is a house, and", null);

        await _bench.RunAsync(_bench.Pictures3());
        (_bench.Caption("a.png"), _bench.Caption("b.png"), _bench.Caption("c.png")).Should().Be(("A house.", null, null));

        await _bench.RunAsync(_bench.Pictures3());
        _bench.Caption("b.png").Should().BeNull("the next run knows it too");
    }

    [Fact]
    public async Task Each_step_can_be_followed_and_a_text_is_saved_before_the_next_picture()
    {
        _bench.Answer = n => n < 2 ? new ComfyAnswer("One.", null) : null;
        _bench.Writer.Start(_bench.Order(_bench.Pictures3()));

        await _bench.Pass(() => _bench.Writer.Current!.Entries[1].Step == CaptionStep.Writing, "the second picture");

        var run = _bench.Writer.Current!;
        run.Entries.Select(e => e.Step).Should().Equal(CaptionStep.Written, CaptionStep.Writing, CaptionStep.Waiting);
        run.Entries[1].Why.Should().BeNull("the model is there since the first picture");
        (run.End, run.IsStopping, _bench.Writer.IsRunning).Should().Be((CaptionRunEnd.None, false, true));
        _bench.Caption("a.png").Should().Be("One.");
        _bench.Answer = _ => new ComfyAnswer("Two.", null);
        await _bench.EndedAsync();
    }

    [Fact]
    public async Task The_picture_the_model_is_loaded_for_says_so()
    {
        _bench.Answer = _ => null;
        _bench.Writer.Start(_bench.Order(_bench.Pictures3()));

        await _bench.Pass(() => _bench.Writer.Current!.Entries[0].Step == CaptionStep.Writing, "the first picture");

        _bench.Writer.Current!.Entries[0].Why.Should().Be("The model is loaded first.");
        _bench.Answer = _ => new ComfyAnswer("One.", null);
        (await _bench.EndedAsync()).Entries.Should().OnlyContain(e => e.Why == null);
    }

    [Theory]
    [InlineData("old", "typed")]
    [InlineData("old", "")]
    [InlineData(null, "typed")]
    public async Task What_the_user_typed_before_its_turn_stays(string? before, string typed)
    {
        var pictures = _bench.Pictures3();
        if (before is not null) _bench.SetCaption("b.png", before);
        var order = _bench.Order(pictures);
        _bench.SetCaption("b.png", typed);

        var run = await _bench.RunAsync(order);

        run.Entries[1].Step.Should().Be(CaptionStep.Skipped);
        run.Entries[1].Why.Should().Be("You changed its caption meanwhile.");
        _bench.Caption("b.png").Should().Be(typed);
        _bench.Jobs.Should().HaveCount(2, "the engine is not asked for it");
    }

    [Fact]
    public async Task What_the_user_typed_while_it_was_written_stays()
    {
        var picture = _bench.Picture("a.png");
        var order = _bench.Order(picture);
        _bench.Answer = _ =>
        {
            _bench.SetCaption("a.png", "typed");
            return new ComfyAnswer("Text.", null);
        };

        var run = await _bench.RunAsync(order);

        run.Entries[0].Step.Should().Be(CaptionStep.Skipped);
        _bench.Caption("a.png").Should().Be("typed");
    }

    [Fact]
    public async Task A_picture_with_the_cursor_in_its_box_comes_last()
    {
        var pictures = _bench.Pictures3();
        var typing = _bench.Writer.Typing(pictures[0].Path);
        _bench.Answer = n =>
        {
            if (n == 2) typing.Dispose();
            return new ComfyAnswer($"Text {n}.", null);
        };

        var run = await _bench.RunAsync(pictures);

        run.Entries.Select(e => e.Text).Should().Equal("Text 3.", "Text 1.", "Text 2.");
    }

    [Fact]
    public async Task With_the_cursor_still_there_it_is_skipped()
    {
        var pictures = _bench.Pictures3();

        // In two windows; one of them has let go.
        _bench.Writer.Typing(pictures[0].Path).Dispose();
        using var typing = _bench.Writer.Typing(pictures[0].Path);

        var run = await _bench.RunAsync(pictures);

        (run.Entries[0].Step, run.Entries[0].Why).Should().Be((CaptionStep.Skipped, "You were writing in its box."));
        _bench.Caption("a.png").Should().BeNull();
    }

    [Fact]
    public async Task Two_pictures_with_one_caption_are_described_once()
    {
        var run = await _bench.RunAsync(_bench.Picture("a.png"), _bench.Picture("a.jpg"));

        run.Entries.Select(e => e.Step).Should().Equal(CaptionStep.Written, CaptionStep.Skipped);
        run.Entries[1].Why.Should().Be("It shares its caption with another picture.");
        _bench.Caption("a.png").Should().Be("Text 1.");
    }

    [Theory]
    [InlineData("❌ Inference failed: Failed to load model", null)]
    [InlineData("  ", null)]
    [InlineData(null, "SimpleQwenVLggufV2: CUDA error")]
    public async Task One_that_does_not_work_is_counted_and_the_run_goes_on(string? text, string? error)
    {
        var pictures = _bench.Pictures3();
        _bench.SetCaption("b.png", "old");
        _bench.Answer = n => n == 2 ? new ComfyAnswer(text, error) : new ComfyAnswer("Text.", null);

        var run = await _bench.RunAsync(pictures);

        (run.End, run.Entries[1].Step, run.Entries[1].Why).Should().Be((CaptionRunEnd.Done, CaptionStep.Failed, "The engine wrote no caption for it."));
        _bench.Caption("b.png").Should().Be("old");
        run.Entries[2].Step.Should().Be(CaptionStep.Written);
    }

    [Fact]
    public async Task Three_in_a_row_end_the_run()
    {
        _bench.Answer = n => new ComfyAnswer(null, $"CUDA error {n}");

        var run = await _bench.RunAsync(_bench.Picture("a.png"), _bench.Picture("b.png"), _bench.Picture("c.png"), _bench.Picture("d.png"));

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "Three pictures in a row did not work, so it is not the pictures. The Console says why."));
        run.Entries[3].Step.Should().Be(CaptionStep.Waiting);
        _bench.Unloads.Should().Be(1);
        var line = _bench.Log.Log.Lines.Should().ContainSingle(l => l.Level >= LineLevel.Warning).Subject;
        (line.Level, line.Source).Should().Be((LineLevel.Error, "CaptionWriter"));
        line.Message.Should().StartWith("Writing 4 captions: failed after ").And.EndWith("(3 pictures in a row did not work)");
        line.Detail.Should().Contain("CUDA error 3");
    }

    [Fact]
    public async Task Three_that_did_not_work_with_one_between_them_do_not()
    {
        _bench.Answer = n => n == 3 ? new ComfyAnswer("Text.", null) : new ComfyAnswer(null, "x");

        var run = await _bench.RunAsync(_bench.Picture("a.png"), _bench.Picture("b.png"), _bench.Picture("c.png"), _bench.Picture("d.png"));

        run.End.Should().Be(CaptionRunEnd.Done);
    }

    [Fact]
    public async Task Pictures_that_cannot_be_read_are_not_the_engines_fault()
    {
        var pictures = new[] { _bench.Picture("a.png"), _bench.Picture("b.png"), _bench.Picture("c.png"), _bench.Picture("d.png"), _bench.Picture("e.png") };
        _bench.Pictures.Unreadable.UnionWith(["a.png", "b.png", "c.png"]);
        File.Delete(pictures[3].Path);

        var run = await _bench.RunAsync(pictures);

        run.End.Should().Be(CaptionRunEnd.Done);
        run.Entries.Select(e => e.Why).Should().Equal(
            "The picture cannot be read.", "The picture cannot be read.", "The picture cannot be read.", "The picture is not there any more.", null);
    }

    [Fact]
    public async Task A_version_that_is_gone_ends_the_run()
    {
        var pictures = _bench.Pictures3();
        _bench.Answer = n =>
        {
            if (n == 1) Directory.Move(_bench.Version.Folder, _bench.Version.Folder + " renamed");
            return new ComfyAnswer("Text.", null);
        };

        var run = await _bench.RunAsync(pictures);

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "This version of the dataset is not there any more."));
        Directory.Exists(_bench.Version.Folder).Should().BeFalse("nothing is written where it was");
        _bench.Jobs.Should().ContainSingle();
    }

    [Fact]
    public async Task Stop_interrupts_the_picture_and_keeps_what_is_written()
    {
        _bench.Answer = n => n == 1 ? new ComfyAnswer("One.", null) : _bench.Process.Comfy.Interrupted.Count > 0 ? new ComfyAnswer(null, "It was interrupted.") : null;
        _bench.Writer.Start(_bench.Order(_bench.Pictures3()));
        await _bench.Pass(() => _bench.Jobs.Count == 2, "the second picture");

        _bench.Writer.Stop();

        _bench.Writer.Current!.IsStopping.Should().BeTrue();
        var run = await _bench.EndedAsync();
        run.End.Should().Be(CaptionRunEnd.Stopped);
        run.Entries.Select(e => e.Step).Should().Equal(CaptionStep.Written, CaptionStep.Waiting, CaptionStep.Waiting);
        _bench.Process.Comfy.Interrupted.Should().Equal(_bench.Jobs[1].Id);
        (_bench.Process.Power, _bench.Unloads).Should().Be((EnginePower.On, 1));
        Directory.GetFiles(_bench.Input).Should().BeEmpty();
        _bench.Log.Line("Writing 3 captions: stopped after * (1 written)").Level.Should().Be(LineLevel.Info);
    }

    [Fact]
    public async Task An_engine_that_does_not_hear_the_stop_is_ended_after_ten_seconds()
    {
        _bench.Answer = _ => null;
        _bench.Writer.Start(_bench.Order(_bench.Pictures3()));
        await _bench.Pass(() => _bench.Jobs.Count == 1, "the first picture");
        var since = _bench.Clock.GetUtcNow();

        _bench.Writer.Stop();

        (await _bench.EndedAsync()).End.Should().Be(CaptionRunEnd.Stopped);
        (_bench.Clock.GetUtcNow() - since).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(10));
        _bench.Process.Stops.Should().Equal(StopReason.Hung);
    }

    [Fact]
    public async Task Without_an_answer_for_five_minutes_the_engine_is_started_anew_and_the_next_picture_comes()
    {
        _bench.Answer = n => n == 1 ? null : new ComfyAnswer("Text.", null);

        var run = await _bench.RunAsync(_bench.Pictures3());

        run.Entries.Select(e => e.Step).Should().Equal(CaptionStep.Failed, CaptionStep.Written, CaptionStep.Written);
        run.Entries[0].Why.Should().Be("The engine gave no answer for 5 minutes.");
        (_bench.Process.Starts, run.End).Should().Be((2, CaptionRunEnd.Done));
        _bench.Process.Stops.Should().Equal(StopReason.Hung);
    }

    [Fact]
    public async Task An_engine_that_ended_by_itself_is_started_once_more_and_gets_the_same_picture_again()
    {
        _bench.Answer = n => n == 2 ? Die() : new ComfyAnswer($"Text {n}.", null);

        var run = await _bench.RunAsync(_bench.Pictures3());

        run.End.Should().Be(CaptionRunEnd.Done);
        run.Entries.Select(e => e.Text).Should().Equal("Text 1.", "Text 3.", "Text 4.");
        _bench.Process.Starts.Should().Be(2);
        _bench.Jobs.Should().OnlyContain(j => j.WasThere, "a start empties the folder, and the copy is made again");
    }

    [Fact]
    public async Task The_second_time_ends_the_run()
    {
        _bench.Answer = n => n is 1 or 3 ? Die() : new ComfyAnswer("Text.", null);

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "The engine ended by itself twice. The Console says why."));
        _bench.Process.Starts.Should().Be(2);
        _bench.Log.Line("Writing 3 captions: failed after * (the engine ended by itself twice)").Level.Should().Be(LineLevel.Error);
    }

    [Fact]
    public async Task An_engine_the_user_stopped_is_not_started_again()
    {
        _bench.Answer = n =>
        {
            if (n < 2) return new ComfyAnswer("Text.", null);
            _ = _bench.Process.StopAsync(StopReason.ByUser);
            throw new HttpRequestException("refused");
        };

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, _bench.Process.Starts).Should().Be((CaptionRunEnd.Stopped, 1));
        run.Entries.Select(e => e.Step).Should().Equal(CaptionStep.Written, CaptionStep.Waiting, CaptionStep.Waiting);
    }

    [Fact]
    public async Task An_engine_that_does_not_start_is_the_reason_and_no_second_error()
    {
        _bench.Process.Fails = "The engine did not start: it ended by itself.";

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, _bench.Process.Fails));
        _bench.Log.Line("Writing 3 captions: stopped after * (the engine did not start)").Level.Should().Be(LineLevel.Warning);
        _bench.Log.Log.Lines.Should().NotContain(l => l.Level == LineLevel.Error, "its start has written one");
    }

    [Fact]
    public async Task Without_its_model_nothing_begins()
    {
        File.Delete(_bench.Engine.Current.Installed!.Model.Projector);

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "The caption model is not there any more. The Engine page can fetch it again."));
        _bench.Process.Starts.Should().Be(0);
        _bench.Engine.Calls.Should().Contain("look");
    }

    // Studio cannot fetch it: it does not know where it came from.
    [Fact]
    public async Task Without_the_users_own_model_the_page_is_where_another_one_is_chosen()
    {
        _bench.Engine.Current = _bench.Engine.Current with { Installed = _bench.Engine.Current.Installed! with { IsOwnModel = true } };
        File.Delete(_bench.Engine.Current.Installed!.Model.Model);

        (await _bench.RunAsync(_bench.Pictures3())).Problem.Should().Be("The caption model is not there any more. Choose one on the Engine page.");
    }

    [Fact]
    public async Task While_another_model_is_tried_out_nothing_begins()
    {
        _bench.Engine.Current = _bench.Engine.Current with { ModelChange = new ModelChange("Newer", false, 0, 0) };

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "Another model is being tried out for the engine. Write the captions when that is over."));
        _bench.Process.Starts.Should().Be(0);
        _bench.Engine.Calls.Should().NotContain("look", "the engine is there");

        _bench.Engine.Current = _bench.Engine.Current with { ModelChange = new ModelChange("Newer", false, 0, 0) { IsOver = true } };
        (await _bench.RunAsync(_bench.Pictures3())).End.Should().Be(CaptionRunEnd.Done);
    }

    // Its drive was switched off after Studio had looked.
    [Fact]
    public async Task An_engine_whose_folder_is_gone_is_the_reason_and_not_its_model()
    {
        Directory.Delete(_bench.Engine.Current.Folder!, true);
        _bench.Engine.OnLook = () => _bench.Engine.Current = _bench.Engine.Current with
        {
            Stage = EngineStage.FolderGone, Installed = null, Problem = "The engine's folder cannot be found.",
        };

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "The engine's folder cannot be found."));
        _bench.Process.Starts.Should().Be(0);
        _bench.Log.Line("Writing 3 captions: failed after * (the engine is not there)").Level.Should().Be(LineLevel.Error);
    }

    [Fact]
    public async Task A_card_that_did_not_answer_when_Studio_looked_is_asked_again()
    {
        var card = _bench.Engine.Current.Card;
        _bench.Engine.Current = _bench.Engine.Current with { Card = new CardVerdict(null, "Its driver does not answer.", "x") };

        var run = await _bench.RunAsync(_bench.Pictures3());
        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "Its driver does not answer."));

        _bench.Engine.OnLook = () => _bench.Engine.Current = _bench.Engine.Current with { Card = card };
        (await _bench.RunAsync(_bench.Order(run.Order.Targets.Select(t => t.Media).ToArray()))).End.Should().Be(CaptionRunEnd.Done);
    }

    [Fact]
    public async Task An_engine_that_is_being_removed_writes_nothing()
    {
        _bench.Engine.Current = _bench.Engine.Current with { IsRemoving = true };

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, run.Problem, _bench.Process.Starts).Should().Be((CaptionRunEnd.Failed, "The engine is being removed.", 0));
        _bench.Engine.Calls.Should().BeEmpty("a look waits until the removal is over");
    }

    // The card's driver may take many seconds to answer.
    [Fact]
    public async Task A_run_can_be_stopped_while_the_engine_is_looked_at()
    {
        _bench.Engine.Current = _bench.Engine.Current with { Card = new CardVerdict(null, "Its driver does not answer.", "x") };
        _bench.Engine.Looking = ct => Task.Delay(Timeout.InfiniteTimeSpan, ct);
        _bench.Writer.Start(_bench.Order(_bench.Pictures3()));
        await Wait.Until(() => _bench.Engine.Calls.Contains("look"), "the look");

        _bench.Writer.Stop();

        await Wait.Until(() => !_bench.Writer.IsRunning, "the run's end");
        (_bench.Writer.Current!.End, _bench.Writer.Current.Problem).Should().Be((CaptionRunEnd.Stopped, null));
    }

    // Its first news is out before it begins: in this moment the engine could be removed, or stopped for having nothing to do.
    [Fact]
    public async Task From_the_first_moment_of_a_run_the_engine_has_work()
    {
        bool? atFirst = null;
        _bench.Writer.Changed += () => atFirst ??= _bench.Process.HasWork;

        await _bench.RunAsync(_bench.Pictures3());

        (atFirst, _bench.Process.HasWork).Should().Be((true, false));
    }

    // The drive of the copies is full: no picture is at fault, and the next one would not work either.
    [Fact]
    public async Task When_no_copy_can_be_written_the_run_ends_and_says_so()
    {
        _bench.Pictures.Fails = new EngineProblemException("The pictures cannot be handed to the engine.", "There is not enough space on the disk.");

        var run = await _bench.RunAsync(_bench.Pictures3());

        (run.End, run.Problem).Should().Be((CaptionRunEnd.Failed, "The pictures cannot be handed to the engine."));
        run.Entries.Should().OnlyContain(e => e.Step == CaptionStep.Waiting);
        var line = _bench.Log.Line("Writing 3 captions: failed after *");
        (line.Level, line.Detail).Should().Be((LineLevel.Error, "The pictures cannot be handed to the engine.\nThere is not enough space on the disk."));
    }

    [Fact]
    public async Task Names_with_an_emoji_are_names_like_any_other()
    {
        var run = await _bench.RunAsync(_bench.Picture("Kätzchen 🐱 1.png"), _bench.Picture("👩‍🚀.jpg"));

        run.End.Should().Be(CaptionRunEnd.Done);
        (_bench.Caption("Kätzchen 🐱 1.png"), _bench.Caption("👩‍🚀.jpg")).Should().Be(("Text 1.", "Text 2."));
        _bench.Jobs.Should().OnlyContain(j => j.Picture.All(char.IsAscii) && j.WasThere);
    }

    // The memory is asked about before the model is taken out of it. In this moment the user stops the engine on its page.
    [Fact]
    public async Task An_engine_that_was_stopped_is_not_started_to_take_its_model_out()
    {
        var looks = 0;
        _bench.Memory.OnLook = () =>
        {
            if (Interlocked.Increment(ref looks) == 1) _ = _bench.Process.StopAsync(StopReason.ByUser);
        };

        (await _bench.RunAsync(_bench.Pictures3())).End.Should().Be(CaptionRunEnd.Done);

        (_bench.Process.Starts, _bench.Process.Power).Should().Be((1, EnginePower.Off));
        _bench.Log.Log.Lines.Should().NotContain(l => l.Level >= LineLevel.Warning);
    }

    [Fact]
    public async Task One_run_at_a_time_and_none_for_nothing()
    {
        _bench.Writer.Start(_bench.Order()).Should().BeFalse();
        _bench.Answer = _ => null;
        _bench.Writer.Start(_bench.Order(_bench.Pictures3())).Should().BeTrue();
        var first = _bench.Writer.Current!.Id;

        _bench.Writer.Start(_bench.Order(_bench.Picture("d.png"))).Should().BeFalse();
        _bench.Writer.Dismiss();
        _bench.Writer.Current.Should().NotBeNull("it is still going on");

        _bench.Answer = _ => new ComfyAnswer("Text.", null);
        await _bench.EndedAsync();
        (await _bench.RunAsync(_bench.Picture("d.png"))).Id.Should().NotBe(first);
        _bench.Writer.Dismiss();
        _bench.Writer.Current.Should().BeNull();
    }

    [Fact]
    public async Task How_long_it_will_take_is_known_after_the_second_picture()
    {
        var left = new List<TimeSpan?>();
        var last = -1;
        _bench.Writer.Changed += () =>
        {
            var run = _bench.Writer.Current!;
            var done = run.Entries.Count(e => e.Step == CaptionStep.Written);
            lock (left)
            {
                if (done <= last) return;
                last = done;
                left.Add(run.Left);
            }
        };
        var asked = 0;
        _bench.Answer = _ => Interlocked.Increment(ref asked) % 5 == 0 ? new ComfyAnswer("Text.", null) : null;

        await _bench.RunAsync(_bench.Picture("a.png"), _bench.Picture("b.png"), _bench.Picture("c.png"), _bench.Picture("d.png"));

        left[..2].Should().OnlyContain(l => l == null);
        left[2].Should().BePositive();
        left[4].Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public async Task All_can_be_taken_back_but_what_was_changed_since()
    {
        var pictures = _bench.Pictures3();
        _bench.SetCaption("a.png", "old a");
        _bench.SetCaption("b.png", "old b");
        await _bench.RunAsync(pictures);
        _bench.SetCaption("b.png", "typed since");

        (await _bench.Writer.TakeBackAsync()).Should().Be(new TakenBack(2, 1, 0));

        (_bench.Caption("a.png"), _bench.Caption("b.png"), _bench.Caption("c.png")).Should().Be(("old a", "typed since", ""));
        _bench.Writer.Current!.Entries.Select(e => e.IsTakenBack).Should().Equal(true, false, true);
        var line = _bench.Log.Line("2 captions taken back, 1 changed since and left as it is");
        (line.Level, line.Detail).Should().Be((LineLevel.Info, "a.png\nc.png"));
        (await _bench.Writer.TakeBackAsync()).Should().Be(new TakenBack(0, 1, 0), "each only once");
    }

    [Fact]
    public async Task One_that_another_program_holds_can_be_taken_back_later()
    {
        var pictures = _bench.Pictures3();
        _bench.SetCaption("b.png", "old b");
        await _bench.RunAsync(pictures);

        using (new FileStream(Path.ChangeExtension(pictures[1].Path, ".txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            (await _bench.Writer.TakeBackAsync()).Should().Be(new TakenBack(2, 0, 1));

        _bench.Writer.Current!.Entries.Select(e => e.IsTakenBack).Should().Equal(true, false, true);
        _bench.Log.Line("1 caption could not be taken back").Level.Should().Be(LineLevel.Warning);

        (await _bench.Writer.TakeBackAsync()).Should().Be(new TakenBack(1, 0, 0));
        _bench.Caption("b.png").Should().Be("old b");
    }

    // Pressed twice, or in two windows.
    [Fact]
    public async Task Asked_for_twice_at_once_they_are_taken_back_once()
    {
        await _bench.RunAsync(_bench.Pictures3());

        var both = await Task.WhenAll(_bench.Writer.TakeBackAsync(), _bench.Writer.TakeBackAsync());

        both.Should().Equal(new TakenBack(3, 0, 0), new TakenBack(3, 0, 0));
        _bench.Log.Line("3 captions taken back");
    }

    [Fact]
    public async Task The_log_tells_of_the_run_and_no_message_names_anything()
    {
        var pictures = new[] { _bench.Picture("a.png"), _bench.Picture("b.png"), _bench.Picture("c.png"), _bench.Picture("d.png") };
        var order = _bench.Order(pictures) with { Wish = new CaptionWish("Describe the secret", "progress_bar", 60, "computer") };
        _bench.SetCaption("c.png", "typed");
        _bench.Answer = n => n == 2 ? new ComfyAnswer(null, "CUDA error") : new ComfyAnswer("A red house.", null);
        _bench.Memory.Next.Enqueue(new CardMemory(3L << 30, []));
        _bench.Memory.Next.Enqueue(new CardMemory(12L << 30, []));

        await _bench.RunAsync(order);

        var start = _bench.Log.Line("Writing 4 captions: started");
        start.Level.Should().Be(LineLevel.Info);
        foreach (var word in new[] { "Progress Bar", "version 1", "Own instruction", "Describe the secret", "progress_bar", "computer" }) start.Detail.Should().Contain(word);
        var one = _bench.Log.Line("Caption 1 of 4: done in * (4 words)");
        (one.Level, one.Detail).Should().Be((LineLevel.Debug, "a.png\nprogress_bar, A red house."));
        var failed = _bench.Log.Line("1 picture got no caption");
        failed.Level.Should().Be(LineLevel.Warning);
        failed.Detail.Should().Contain("b.png").And.Contain("CUDA error");
        _bench.Log.Line("Writing 4 captions: done in * (2 written, 1 without a text, 1 skipped because the user typed one)").Detail.Should().Contain("c.png");
        _bench.Log.Line("The graphics card has its memory back (9.0 GB)").Level.Should().Be(LineLevel.Info);
        _bench.Log.NoMessageHolds("a.png", "b.png", "c.png", "Progress Bar", "secret", "red house", "CUDA", "computer");
    }

    private ComfyAnswer Die()
    {
        _bench.Process.Die();
        throw new HttpRequestException("refused");
    }

    // ---------- "Fix all" (#220) ----------

    private CaptionOrder Fix(params DatasetMedia[] pictures) => _bench.Order(pictures) with { IsFix = true };

    private string VersionFolder => _bench.Order(_bench.Picture("a.png")).Version.Folder;

    [Fact]
    public async Task What_several_fixes_have_written_is_taken_back_as_one()
    {
        var pictures = _bench.Pictures3();
        foreach (var name in (string[])["a", "b", "c"]) _bench.SetCaption($"{name}.png", $"old {name}");
        await _bench.RunAsync(Fix(pictures[0], pictures[1]));
        _bench.Writer.Dismiss();
        await _bench.RunAsync(Fix(pictures[2]));
        await _bench.RunAsync(_bench.Order(_bench.Picture("d.png")));
        _bench.Writer.WrittenIn(VersionFolder).Select(w => (w.Target.Media.Name, w.IsFix)).Should().Equal(("a.png", true), ("b.png", true), ("c.png", true), ("d.png", false));
        _bench.SetCaption("b.png", "typed since");

        (await _bench.Writer.TakeFixesBackAsync(VersionFolder)).Should().Be(new TakenBack(2, 1, 0));

        (_bench.Caption("a.png"), _bench.Caption("b.png"), _bench.Caption("c.png")).Should().Be(("old a", "typed since", "old c"));
        _bench.Caption("d.png").Should().NotBeNullOrEmpty("another run wrote it");
        _bench.Writer.WrittenIn(VersionFolder).Select(w => (w.Target.Media.Name, w.IsFix)).Should().Equal(("b.png", false), ("d.png", false));
        _bench.Log.Line("2 captions taken back, 1 changed since and left as it is").Detail.Should().Be("c.png\na.png");
    }

    [Fact]
    public async Task One_that_was_fixed_twice_is_again_what_it_was_first()
    {
        var picture = _bench.Picture("a.png");
        _bench.SetCaption("a.png", "old");
        await _bench.RunAsync(Fix(picture));
        await _bench.RunAsync(Fix(picture));

        using (new FileStream(Path.ChangeExtension(picture.Path, ".txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            (await _bench.Writer.TakeFixesBackAsync(VersionFolder)).Should().Be(new TakenBack(0, 0, 1));
        (await _bench.Writer.TakeFixesBackAsync(VersionFolder)).Should().Be(new TakenBack(1, 0, 0));

        _bench.Caption("a.png").Should().Be("old");
        _bench.Writer.WrittenIn(VersionFolder).Should().BeEmpty();
        _bench.Writer.Current!.Entries.Should().OnlyContain(e => e.IsTakenBack);
    }

    [Fact]
    public async Task What_the_run_took_back_is_not_taken_back_again()
    {
        var pictures = _bench.Pictures3();
        await _bench.RunAsync(Fix(pictures[0]));
        await _bench.RunAsync(Fix(pictures[1]));

        (await _bench.Writer.TakeBackAsync()).Should().Be(new TakenBack(1, 0, 0));
        (await _bench.Writer.TakeFixesBackAsync(VersionFolder)).Should().Be(new TakenBack(1, 0, 0));
    }

    [Fact]
    public async Task The_list_of_what_was_written_is_another_one_only_when_something_changed()
    {
        await _bench.RunAsync(Fix(_bench.Picture("a.png")));
        var list = _bench.Writer.WrittenIn(VersionFolder);

        _bench.Writer.Dismiss();

        list.Should().ContainSingle();
        _bench.Writer.WrittenIn(VersionFolder.ToUpperInvariant()).Should().BeSameAs(list);
    }

    // "It's fine", or "Trash", while the run goes on.
    [Fact]
    public async Task What_the_user_wants_left_is_not_written()
    {
        var pictures = _bench.Pictures3();
        foreach (var name in (string[])["a", "b", "c"]) _bench.SetCaption($"{name}.png", $"old {name}");
        _bench.Answer = _ =>
        {
            _bench.Writer.Leave([pictures[0].Path, pictures[2].Path]);
            return new ComfyAnswer("Text.", null);
        };

        var run = await _bench.RunAsync(Fix(pictures));

        run.Entries.Select(e => e.Step).Should().Equal(CaptionStep.Skipped, CaptionStep.Written, CaptionStep.Skipped);
        run.Entries[2].Why.Should().Be("You did not want another one.");
        (_bench.Caption("a.png"), _bench.Caption("b.png"), _bench.Caption("c.png")).Should().Be(("old a", "Text.", "old c"));
        _bench.Jobs.Should().HaveCount(2);
        _bench.Log.Messages.Should().Contain(m => m.Contains("1 written, 2 left as the user wanted"));
    }
}
