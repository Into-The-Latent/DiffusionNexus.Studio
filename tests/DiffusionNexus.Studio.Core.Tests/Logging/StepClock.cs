namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>A clock that stands still until the test moves it, in a time zone of its own.</summary>
internal sealed class StepClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 13, 2, 11, 123, TimeSpan.Zero);

    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");

    public override DateTimeOffset GetUtcNow() => Now;

    public override long GetTimestamp() => Now.UtcTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override TimeZoneInfo LocalTimeZone => Zone;
}
