using System.Diagnostics;
using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>
/// Civitai's description HTML as plain text. The detail panel shows the result as text, never as HTML, so
/// it must never throw, whatever the HTML looks like.
/// </summary>
public class DescriptionTextTests
{
    [Theory]
    [InlineData("<p>a</p><p>b</p>", "a\n\nb")]
    [InlineData("x<br>y", "x\ny")]
    [InlineData("<ul><li>a</li><li>b</li></ul>", "• a\n• b")]
    [InlineData("&amp;&lt;", "&<")]
    [InlineData("<script>alert(1)</script>hi", "hi")]
    [InlineData("<style>p { color: red; }</style>hi", "hi")]
    public void ToPlainText_turns_html_into_text(string html, string expected)
        => DescriptionText.ToPlainText(html).Should().Be(expected);

    [Fact]
    public void ToPlainText_of_null_is_empty()
        => DescriptionText.ToPlainText(null).Should().BeEmpty();

    /// <summary>Civitai's editor wraps list items in paragraphs: the bullet and its text stay on one line.</summary>
    [Fact]
    public void ToPlainText_keeps_a_paragraph_in_a_list_item_on_the_bullet_line()
        => DescriptionText.ToPlainText("<p>Use:</p><ul><li><p>a</p></li><li><p>b</p></li></ul><p>End</p>")
            .Should().Be("Use:\n\n• a\n• b\n\nEnd");

    [Fact]
    public void ToPlainText_uses_lf_line_breaks_and_collapses_long_runs()
        => DescriptionText.ToPlainText("a\r\n\r\n\r\n\r\nb<br/><br /><br><br>c")
            .Should().Be("a\n\nb\n\nc");

    [Fact]
    public void ToPlainText_decodes_entities_after_stripping_tags_so_escaped_markup_stays_text()
        => DescriptionText.ToPlainText("<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>")
            .Should().Be("<script>alert(1)</script>");

    [Theory]
    [InlineData("<p>unclosed <b>bold", "unclosed bold")]
    [InlineData("a < b and c > d", "a < b and c > d")]
    [InlineData("lone <", "lone <")]
    [InlineData("<ul><li>a<ul><li>b</li></ul></li></ul>", "• a\n• b")]
    [InlineData("<script>never closed", "never closed")]
    [InlineData("<p", "<p")]
    public void ToPlainText_survives_malformed_html(string html, string expected)
        => DescriptionText.ToPlainText(html).Should().Be(expected);

    [Fact]
    public void ToPlainText_handles_very_long_malformed_input_quickly()
    {
        var inputs = new[]
        {
            string.Concat(Enumerable.Repeat("<script", 20_000)),
            string.Concat(Enumerable.Repeat("<li><p", 20_000)),
            new string('<', 200_000),
            string.Concat(Enumerable.Repeat("<p>a</p>", 50_000)),
        };

        var watch = Stopwatch.StartNew();
        foreach (var html in inputs)
        {
            var act = () => DescriptionText.ToPlainText(html);
            act.Should().NotThrow();
        }

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }
}
