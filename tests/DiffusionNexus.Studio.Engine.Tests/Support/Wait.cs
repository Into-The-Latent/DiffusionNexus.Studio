using FluentAssertions;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>Waiting for what runs beside the test. The guard is for a hanging test only: a busy PC fails none (#99).</summary>
internal static class Wait
{
    public static readonly TimeSpan Guard = TimeSpan.FromSeconds(60);

    public static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + Guard;
        while (!condition())
        {
            if (DateTime.UtcNow > until) condition().Should().BeTrue($"the test waited for {what}");
            await Task.Delay(10);
        }
    }
}
