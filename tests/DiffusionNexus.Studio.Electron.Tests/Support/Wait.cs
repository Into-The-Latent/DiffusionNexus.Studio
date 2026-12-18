using FluentAssertions;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

internal static class Wait
{
    /// <summary>Polls until the condition holds; fails the test after five seconds.</summary>
    public static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                condition().Should().BeTrue($"the test waited for {what}");
            await Task.Delay(10);
        }
    }
}
