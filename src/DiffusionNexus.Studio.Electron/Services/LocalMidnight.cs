namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>For what changes with the day: "Today" on the Recipes page (#49) and in the Gallery (#76).</summary>
internal static class LocalMidnight
{
    /// <summary>From now to the next local midnight; at least a moment, so a timer that fires early simply fires again.</summary>
    public static TimeSpan In(TimeProvider clock)
    {
        var now = clock.GetLocalNow();
        var midnight = now.Date.AddDays(1);
        var next = new DateTimeOffset(midnight, clock.LocalTimeZone.GetUtcOffset(midnight));
        var due = next - now;
        return due > TimeSpan.FromMilliseconds(1) ? due : TimeSpan.FromMilliseconds(1);
    }
}
