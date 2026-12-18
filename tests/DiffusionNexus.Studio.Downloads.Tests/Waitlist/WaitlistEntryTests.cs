using DiffusionNexus.Studio.Downloads.Waitlist;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Waitlist;

/// <summary>
/// What the clock makes of an entry: the old app's <c>CivitaiWaitlistEntryTests</c> for <c>RefreshAvailability</c>, under
/// the new types. A date that passed makes a waiting entry free; Paid and Gone never change by the clock.
/// </summary>
public sealed class WaitlistEntryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    internal static WaitlistEntry Entry(DateTimeOffset? freeAt, WaitState state = WaitState.Waiting, int versionId = 2) => new(
        ModelId: 1, VersionId: versionId, ModelName: "Model", VersionName: "v1", BaseModel: "Krea 2", Category: "Style",
        FileName: "model.safetensors", SizeBytes: 1024, Sha256: null, PictureUrl: null, IsNsfw: false,
        AddedAt: Now.AddDays(-1), FreeAt: freeAt, LastCheckedAt: null, State: state, Note: null);

    [Fact]
    public void AFutureDate_Waits()
    {
        var e = Entry(Now.AddDays(2)).At(Now);

        e.State.Should().Be(WaitState.Waiting);
        e.IsFree.Should().BeFalse();
    }

    [Fact]
    public void APassedDate_IsFree()
    {
        var e = Entry(Now.AddMinutes(-1)).At(Now);

        e.State.Should().Be(WaitState.Free);
        e.IsFree.Should().BeTrue();
    }

    [Fact]
    public void AFreeOne_WhoseDateMovedIntoTheFuture_WaitsAgain()
    {
        // A check found that the creator extended early access.
        Entry(Now.AddDays(3), WaitState.Free).At(Now).State.Should().Be(WaitState.Waiting);
    }

    [Theory]
    [InlineData(WaitState.Paid)]
    [InlineData(WaitState.Gone)]
    public void PaidAndGone_NeverChangeByTheClock(WaitState state)
    {
        Entry(Now.AddDays(-5), state).At(Now).State.Should().Be(state);
        Entry(Now.AddDays(5), state).At(Now).State.Should().Be(state);
        Entry(null, state).At(Now).State.Should().Be(state);
    }

    [Fact]
    public void CheckFailed_WithAPassedDate_IsFree()
    {
        // A failed check must not pin the entry: the click on Download asks Civitai again anyway.
        Entry(Now.AddMinutes(-1), WaitState.CheckFailed).At(Now).State.Should().Be(WaitState.Free);
    }

    [Fact]
    public void CheckFailed_WithADateAhead_StaysCheckFailed()
    {
        Entry(Now.AddDays(1), WaitState.CheckFailed).At(Now).State.Should().Be(WaitState.CheckFailed);
    }

    [Fact]
    public void NoDate_AndNotFree_StaysWaiting()
    {
        Entry(null).At(Now).State.Should().Be(WaitState.Waiting);
    }

    [Fact]
    public void NoDate_AndFree_StaysFree()
    {
        // A check that found it free keeps Civitai's date, which may be none.
        Entry(null, WaitState.Free).At(Now).State.Should().Be(WaitState.Free);
    }

    [Fact]
    public void At_ChangesNothingElse()
    {
        var entry = Entry(Now.AddMinutes(-1));

        entry.At(Now).Should().Be(entry with { State = WaitState.Free });
    }
}
