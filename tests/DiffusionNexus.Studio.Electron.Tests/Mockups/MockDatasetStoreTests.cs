using DiffusionNexus.Studio.Electron.Mockups;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Mockups;

/// <summary>The in-memory sample data behind the mockup dataset pages. Nothing is ever written to disk.</summary>
public class MockDatasetStoreTests
{
    [Fact]
    public void Anime_Girl_seed_matches_the_mockup()
    {
        var anime = new MockDatasetStore().Find("anime-girl")!;

        anime.Name.Should().Be("Anime Girl");
        anime.Versions.Select(v => (v.Number, v.Images.Count, v.Nsfw)).Should().Equal((1, 30, true), (2, 41, false), (3, 48, false));

        var v3 = anime.Versions.Single(v => v.Number == 3);
        v3.Images.Count(i => i.Flag == MockImageFlag.Blurry).Should().Be(2);
        v3.Images.Count(i => i.Flag == MockImageFlag.Duplicate).Should().Be(1);
        v3.Images[0].Name.Should().Be("img_001.png");
        v3.Images[1].Flag.Should().Be(MockImageFlag.Blurry);
        v3.Images[4].Flag.Should().Be(MockImageFlag.Duplicate);
        v3.Images[9].Flag.Should().Be(MockImageFlag.Blurry);
    }

    [Fact]
    public void There_are_three_datasets_and_one_has_small_images()
    {
        var store = new MockDatasetStore();

        store.All.Should().HaveCount(3);
        store.All.Select(d => d.Id).Should().OnlyHaveUniqueItems();
        store.All.SelectMany(d => d.Versions).SelectMany(v => v.Images).Should().Contain(i => i.Flag == MockImageFlag.Small);
    }

    [Fact]
    public void Find_of_an_unknown_id_is_null()
    {
        new MockDatasetStore().Find("nope").Should().BeNull();
    }

    [Fact]
    public void AddVersion_copies_images_and_numbers_after_the_highest()
    {
        var store = new MockDatasetStore();
        var v2 = store.Find("anime-girl")!.Versions.Single(v => v.Number == 2);
        v2.Images[0].Caption = "edited";

        var added = store.AddVersion("anime-girl", fromNumber: 2);

        added.Number.Should().Be(4);
        added.Nsfw.Should().BeFalse();
        added.Images.Select(i => i.Name).Should().Equal(v2.Images.Select(i => i.Name));
        added.Images[0].Caption.Should().Be("edited");
        store.Find("anime-girl")!.Versions.Should().Contain(added);

        // A copy, not the same images: editing the new version leaves the old one alone.
        added.Images[0].Caption = "changed again";
        v2.Images[0].Caption.Should().Be("edited");
    }

    [Fact]
    public void ToggleNsfw_flips_the_flag()
    {
        var store = new MockDatasetStore();

        store.ToggleNsfw("anime-girl", 3);
        store.Find("anime-girl")!.Versions.Single(v => v.Number == 3).Nsfw.Should().BeTrue();

        store.ToggleNsfw("anime-girl", 3);
        store.Find("anime-girl")!.Versions.Single(v => v.Number == 3).Nsfw.Should().BeFalse();
    }

    [Fact]
    public void Each_store_has_its_own_data()
    {
        var first = new MockDatasetStore();
        first.ToggleNsfw("anime-girl", 3);

        new MockDatasetStore().Find("anime-girl")!.Versions.Single(v => v.Number == 3).Nsfw.Should().BeFalse();
    }
}
