using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Installing;

/// <summary>One installation at a time in the whole app (#190).</summary>
public sealed class InstallTurnTests
{
    private readonly InstallTurn _turn = new();

    [Fact]
    public async Task The_first_has_it_at_once_and_the_others_hear_for_whom_they_wait()
    {
        List<string> b = [], c = [];
        var first = await _turn.TakeAsync("A", _ => throw new InvalidOperationException("nobody is before it"), default);
        var second = _turn.TakeAsync("B", b.Add, default);
        var third = _turn.TakeAsync("C", c.Add, default);
        (second.IsCompleted, third.IsCompleted).Should().Be((false, false));

        first.Dispose();
        var next = await second.WaitAsync(Wait.Guard);
        third.IsCompleted.Should().BeFalse();
        next.Dispose();
        next.Dispose();
        (await third.WaitAsync(Wait.Guard)).Dispose();

        b.Should().Equal("A");
        c.Should().Equal("A", "B");
        (await _turn.TakeAsync("D", null, default)).Dispose();
    }

    [Fact]
    public async Task Whoever_stops_waiting_holds_up_nobody()
    {
        using var stop = new CancellationTokenSource();
        var first = await _turn.TakeAsync("A", null, default);
        var second = _turn.TakeAsync("B", null, stop.Token);
        var third = _turn.TakeAsync("C", null, default);

        await stop.CancelAsync();
        await FluentActions.Awaiting(() => second).Should().ThrowAsync<OperationCanceledException>();
        first.Dispose();

        (await third.WaitAsync(Wait.Guard)).Dispose();
    }

    // Else the one behind it may say "I wait for B" after its own work has begun.
    [Fact]
    public async Task The_others_hear_it_before_the_next_one_begins_and_an_error_of_theirs_holds_up_nobody()
    {
        Task<IDisposable>? second = null;
        bool? hadBegun = null;
        var first = await _turn.TakeAsync("A", null, default);
        second = _turn.TakeAsync("B", null, default);
        _ = _turn.TakeAsync("C", name =>
        {
            if (name != "B") return;

            hadBegun = second.IsCompleted;
            throw new InvalidOperationException("its page is gone");
        }, default);

        FluentActions.Invoking(first.Dispose).Should().Throw<InvalidOperationException>();
        (await second.WaitAsync(Wait.Guard)).Should().NotBeNull();
        hadBegun.Should().BeFalse();
    }
}
