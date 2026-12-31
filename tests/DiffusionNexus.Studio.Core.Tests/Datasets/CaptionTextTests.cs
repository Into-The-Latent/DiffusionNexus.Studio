using DiffusionNexus.Studio.Core.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>What is made of the engine's answer before it is a caption (#117).</summary>
public sealed class CaptionTextTests
{
    [Theory]
    [InlineData("a red car", "", "", "a red car")]
    [InlineData("  a red\n\n car \t", "", "", "a red car")]
    [InlineData("a red car", " p0gr355 ", "", "p0gr355, a red car")]
    // The model may say it by itself: once is enough, however it is written there.
    [InlineData("p0gr355, a red car", "p0gr355", "", "p0gr355, a red car")]
    [InlineData("P0GR355 a red car", "p0gr355", "", "p0gr355, a red car")]
    [InlineData("p0gr3556, a red car", "p0gr355", "", "p0gr355, p0gr3556, a red car")]
    // Nothing is no caption, with or without a trigger word.
    [InlineData("  ", "p0gr355", "", "")]
    public void Finish_puts_the_trigger_word_first_and_white_space_right(string answer, string trigger, string leaveOut, string caption) =>
        CaptionText.Finish(answer, trigger, leaveOut).Should().Be(caption);

    [Theory]
    [InlineData("Art of a party", "art", "of a party")]
    [InlineData("A photo of a cat.", "a photo of", "a cat.")]
    [InlineData("cat, watermark, sofa", "Watermark", "cat, sofa")]
    [InlineData("cat, watermark", "watermark", "cat")]
    [InlineData("watermark, cat, text", "watermark , text", "cat")]
    // Never a pattern: a dot is a dot, a bracket a bracket.
    [InlineData("keyboard (computer), v1.5, v125", "(computer), v1.5", "keyboard, v125")]
    [InlineData("a cat sits. It looks tired.", "tired", "a cat sits. It looks.")]
    [InlineData("a cat", "a, cat", "")]
    [InlineData("a cat", " , ,", "a cat")]
    public void Finish_leaves_words_out_as_whole_words(string answer, string leaveOut, string caption) =>
        CaptionText.Finish(answer, "", leaveOut).Should().Be(caption);

    [Fact]
    public void Finish_leaves_punctuation_alone_when_no_word_was_taken_out() =>
        CaptionText.Finish("wait ... , what", "", "cat").Should().Be("wait ... , what");

    [Fact]
    public void CommonFirstWord_is_never_a_word_the_instruction_asks_for() => CaptionText.CommonFirstWord(["Woman, red coat", "Woman, blue hat"]).Should().BeEmpty();

    [Theory]
    [InlineData("p0gr355", "p0gr355, a", "p0gr355, b", "")]
    [InlineData("p0gr355", "p0gr355, a", "  ", "p0gr355 , b")]
    [InlineData("", "p0gr355, a", "a red car")]
    [InlineData("", "a red car, big", "a red car, small")]
    [InlineData("", "p0gr355, a", "P0GR355, b")]
    // One caption says nothing: its first word may just be the first tag.
    [InlineData("", "cat, sofa")]
    [InlineData("")]
    public void CommonFirstWord_is_the_word_every_caption_begins_with(string word, params string[] captions) =>
        CaptionText.CommonFirstWord(captions).Should().Be(word);

    [Theory]
    [InlineData("Describe it. ", null, "Describe it.")]
    [InlineData("Describe it.", 40, "Describe it. Use at most 40 words.")]
    [InlineData("Describe it.", 1, "Describe it. Use at most 1 word.")]
    [InlineData("use 200 words", 40, "use 200 words. Use at most 40 words.")]
    [InlineData("What is it?", 40, "What is it? Use at most 40 words.")]
    public void Instruction_says_how_many_words(string instruction, int? most, string sent) =>
        CaptionText.Instruction(instruction, most).Should().Be(sent);

    [Theory]
    [InlineData("", 0)]
    [InlineData(" \n", 0)]
    [InlineData("a red  car,\nbig", 4)]
    public void Words_counts_them(string text, int words) => CaptionText.Words(text).Should().Be(words);
}
