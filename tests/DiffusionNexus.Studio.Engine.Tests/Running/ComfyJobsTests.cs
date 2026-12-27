using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Running;

public sealed class ComfyJobsTests
{
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeComfy _comfy = new();

    [Fact]
    public async Task It_waits_until_there_is_an_answer()
    {
        var asked = 0;
        _comfy.Answer = (_, _) => ++asked < 4 ? null : new ComfyAnswer("A red house.", null);

        var job = ComfyJobs.RunAsync(_comfy, CaptionJob.Unload(), _clock, default);

        (await Pass(job)).Text.Should().Be("A red house.");
    }

    [Fact]
    public async Task One_that_never_answers_ends_after_five_minutes()
    {
        _comfy.Answer = (_, _) => null;
        var since = _clock.GetUtcNow();

        var job = ComfyJobs.RunAsync(_comfy, CaptionJob.Unload(), _clock, default);

        await FluentActions.Awaiting(() => Pass(job)).Should().ThrowAsync<TimeoutException>();
        (_clock.GetUtcNow() - since).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_PC_that_slept_has_not_waited()
    {
        var asked = 0;
        _comfy.Answer = (_, _) => ++asked < 4 ? null : new ComfyAnswer("A red house.", null);
        var job = ComfyJobs.RunAsync(_comfy, CaptionJob.Unload(), _clock, default);
        await Wait.Until(() => _clock.Timers == 1, "the first look");

        _clock.Advance(TimeSpan.FromHours(8));

        (await Pass(job)).Text.Should().Be("A red house.");
    }

    private async Task<ComfyAnswer> Pass(Task<ComfyAnswer> job)
    {
        for (var i = 0; i < 2000 && !job.IsCompleted; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(2);
        }

        return await job.WaitAsync(Wait.Guard);
    }
}
