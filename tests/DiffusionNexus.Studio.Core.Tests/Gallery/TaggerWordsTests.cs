using DiffusionNexus.Studio.Core.Gallery;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Gallery;

/// <summary>The tagger's list of words and what is said of a picture (#82): the old app's tests of <c>ImageTaggingService</c>, ported, and what is new.</summary>
public class TaggerWordsTests
{
    private const string Header = "tag_id,name,category,count\n";
    private const string Ratings = "1,general,9,0\n2,sensitive,9,0\n3,questionable,9,0\n4,explicit,9,0\n";

    private static TaggerWords Read(string csv) => TaggerWords.Read(new StringReader(csv));

    // ---------- the list ----------

    [Fact]
    public void TheList_IsReadInItsOrder_WithoutItsHeaderAndBlankLines()
    {
        var words = Read(Header + "1,general,9,0\n2,sensitive,9,0\n3,1girl,0,412\n\n4,character_a,4,50\n");

        words.All.Should().Equal(("general", "9"), ("sensitive", "9"), ("1girl", "0"), ("character_a", "4"));
        words.Count.Should().Be(4);
        words.Ratings.Should().Equal("general", "sensitive");
    }

    [Theory]
    [InlineData("")]
    [InlineData(Header)]
    public void AListWithoutWords_IsRefused(string csv) =>
        ((Func<TaggerWords>)(() => Read(csv))).Should().Throw<InvalidDataException>().WithMessage("*empty*");

    // The old app found this out only at the first picture, and said it of every one.
    [Fact]
    public void AListWithoutRatings_IsRefused() =>
        ((Func<TaggerWords>)(() => Read(Header + "3,1girl,0,412\n"))).Should().Throw<InvalidDataException>().WithMessage("*no ratings*");

    // The one word of the real list that is quoted. The old app kept the quotation marks of the file.
    [Theory]
    [InlineData("5,\"don't_say_\"\"lazy\"\"\",0,612", "don't_say_\"lazy\"")]
    [InlineData("5,\"one,_two\",0,612", "one,_two")]
    public void AQuotedWord_IsItsText(string line, string word) =>
        Read(Header + Ratings + line).All[^1].Should().Be((word, "0"));

    // ---------- what is said ----------

    [Fact]
    public void TheStrongestRating_AndTheTagsFromTheThresholdOn_StrongestFirst()
    {
        var words = Read(Header + Ratings + "5,1girl,0,0\n6,outdoor,0,0\n7,dog,0,0\n8,character_a,4,0\n");

        var said = words.Choose([0.05f, 0.85f, 0.08f, 0.02f, 0.92f, 0.10f, 0.40f, 0.60f]);

        (said.RatingLabel, said.RatingScore).Should().Be(("sensitive", (double)0.85f));
        said.Tags.Should().Equal(new GalleryTag("1girl", 0.92f), new GalleryTag("character_a", 0.60f), new GalleryTag("dog", 0.40f));
    }

    [Fact]
    public void TheThresholdItself_IsEnough_AndAWordOfAnotherCategory_IsNeverSaid()
    {
        var words = Read(Header + Ratings + "5,exact,0,0\n6,below,0,0\n7,artist,1,0\n");

        words.Choose([1f, 0f, 0f, 0f, 0.35f, 0.3499f, 0.99f]).Tags.Select(t => t.Name).Should().Equal("exact");
    }

    [Fact]
    public void AWordThatIsListedTwice_IsSaidOnce_WithItsStrongestNumber()
    {
        var words = Read(Header + Ratings + "5,dog,0,0\n6,dog,4,0\n");

        words.Choose([1f, 0f, 0f, 0f, 0.5f, 0.7f]).Tags.Should().Equal(new GalleryTag("dog", 0.7f));
    }

    [Fact]
    public void AnAnswerThatDoesNotFitTheList_IsRefused()
    {
        var words = Read(Header + Ratings);

        ((Action)(() => words.Choose([0.1f, 0.2f]))).Should().Throw<InvalidDataException>().WithMessage("*2 numbers for 4 words*");
    }

    [Fact]
    public void AnAnswerWithoutNumbers_IsNoRating()
    {
        var words = Read(Header + Ratings + "5,dog,0,0\n");

        ((Action)(() => words.Choose([float.NaN, float.NaN, float.NaN, float.NaN, float.NaN]))).Should().Throw<InvalidDataException>();
        words.Choose([float.NaN, 0.1f, float.NaN, float.NaN, float.NaN]).RatingLabel.Should().Be("sensitive");
    }

    // The dataset check (#141): what is in the picture, without who it is and without the rating.
    [Fact]
    public void TheGeneralScores_AreThoseOfTheGeneralWords_InTheListsOrder()
    {
        var words = Read(Header + Ratings + "5,dog,0,0\n6,character_a,4,0\n7,cat,0,0\n");

        words.General.Should().Equal("dog", "cat");
        words.GeneralScores([1f, 0f, 0f, 0f, 0.5f, 0.7f, 0.25f]).Should().Equal((Half)0.5, (Half)0.25);
        ((Action)(() => words.GeneralScores([0.1f]))).Should().Throw<InvalidDataException>();
    }

    // ---------- the square ----------

    [Theory]
    [InlineData(100, 50, 32, 32, 16, 0, 8)]
    [InlineData(50, 100, 32, 16, 32, 8, 0)]
    [InlineData(64, 64, 32, 32, 32, 0, 0)]
    [InlineData(10, 5, 32, 32, 16, 0, 8)] // Smaller than the square: made larger, as the old app does.
    [InlineData(4000, 50, 32, 32, 1, 0, 15)] // 0.4 px high.
    [InlineData(50, 4000, 32, 1, 32, 15, 0)]
    [InlineData(4000, 64, 32, 32, 1, 0, 15)]
    [InlineData(1024, 1536, 448, 299, 448, 74, 0)] // An odd rest: 74 on the left, 75 on the right.
    public void ThePicture_FillsTheSquaresLongSide_AndLiesInItsMiddle(int width, int height, int size, int w, int h, int left, int top) =>
        TaggerSquare.Of(width, height, size).Should().Be(new TaggerSquare(w, h, left, top));

    [Fact]
    public void APictureWithoutASide_IsRefused() =>
        ((Action)(() => TaggerSquare.Of(0, 5, 32))).Should().Throw<ArgumentOutOfRangeException>();
}
