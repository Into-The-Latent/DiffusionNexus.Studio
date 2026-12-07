using DiffusionNexus.Studio.Core.Content;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Content;

/// <summary>The one rule every list in Studio filters through: SFW hides NSFW items, and says how many.</summary>
public class ContentRulesTests
{
    [Theory]
    [InlineData(false, ContentMode.Sfw, true)]
    [InlineData(true, ContentMode.Sfw, false)]
    [InlineData(false, ContentMode.Nsfw, true)]
    [InlineData(true, ContentMode.Nsfw, true)]
    public void IsVisible_truth_table(bool isNsfw, ContentMode mode, bool visible)
    {
        ContentRules.IsVisible(isNsfw, mode).Should().Be(visible);
    }

    [Fact]
    public void Filter_keeps_order_and_counts_hidden()
    {
        var items = new[] { ("a", true), ("b", false), ("c", true), ("d", false) };

        var sfw = ContentRules.Filter(items, i => i.Item2, ContentMode.Sfw);
        sfw.Items.Select(i => i.Item1).Should().Equal("b", "d");
        sfw.HiddenCount.Should().Be(2);

        var nsfw = ContentRules.Filter(items, i => i.Item2, ContentMode.Nsfw);
        nsfw.Items.Select(i => i.Item1).Should().Equal("a", "b", "c", "d");
        nsfw.HiddenCount.Should().Be(0);
    }

    [Fact]
    public void Filter_of_nothing_is_empty()
    {
        var result = ContentRules.Filter(Array.Empty<string>(), _ => true, ContentMode.Sfw);

        result.Items.Should().BeEmpty();
        result.HiddenCount.Should().Be(0);
    }
}
