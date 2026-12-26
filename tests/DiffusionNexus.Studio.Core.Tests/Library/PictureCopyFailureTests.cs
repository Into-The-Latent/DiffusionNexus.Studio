using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>How long a noted failure of a picture's copy is left alone (#51).</summary>
public class PictureCopyFailureTests
{
    [Theory]
    [InlineData("not-a-picture", 1)]
    [InlineData("refused", 1)]
    [InlineData("not-now", 1)]
    [InlineData("gone", 30)]
    [InlineData("not-civitai", 30)]
    [InlineData("too-large", 30)]
    [InlineData("HttpError", 30)]
    [InlineData(null, 30)]
    public void RetryAfter_IsADayForWhatMayPass_And30DaysForEveryOtherWord(string? word, int days) =>
        PictureCopyFailure.RetryAfter(word).Should().Be(TimeSpan.FromDays(days));

    // The column of the row holds 30 characters.
    [Fact]
    public void EveryWord_FitsItsColumn() =>
        new[]
        {
            PictureCopyFailure.Gone, PictureCopyFailure.NotCivitai, PictureCopyFailure.TooLarge, PictureCopyFailure.NotAPicture,
            PictureCopyFailure.Refused, PictureCopyFailure.NotNow,
        }.Should().OnlyHaveUniqueItems().And.OnlyContain(w => w.Length <= 30);
}
