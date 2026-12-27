using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Services.Comparing;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Comparing;

/// <summary>Pictures that the Gallery, a dataset or the viewer sends to the Image Comparer (#113).</summary>
public sealed class ComparerSessionSendTests : IDisposable
{
    private readonly ComparerBench _bench = new();

    private ComparerSession Session => _bench.Session;

    private ComparerState State => _bench.State;

    public void Dispose() => _bench.Dispose();

    private Task SendAsync(params string[] paths) => Session.SendAsync([.. paths.Select(p => new SentPicture(ComparerBench.Media(p), false))], 0);

    private string Of(string dataset, int version, string name) => _bench.Files.PathOf(dataset, $"V{version}", name + ".png");

    // ---------- one picture ----------

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task OneOfADataset_IsComparedWithTheVersionBefore(int version)
    {
        _bench.Version("P", 1, "a", "b", "c").Version("P", 2, "a", "b", "c").Version("P", 3, "a", "b", "c");

        await SendAsync(Of("P", version, "b"));

        _bench.Stage.Should().Be($"P V{version - 1}/b > P V{version}/b");
        State.Before!.Source.Should().Be(new DatasetSource("P", version - 1));
        State.After!.Source.Should().Be(new DatasetSource("P", version));
        (State.Pairs.Count, State.Index, State.IsPair).Should().Be((3, 1, true));
    }

    [Fact]
    public async Task OneOfADataset_IsComparedWithTheVersionItsOwnWasMadeFrom()
    {
        _bench.Version("P", 1, "a").Version("P", 2, "a").Version("P", 3, "a");
        _bench.Files.Settings("P", """{ "VersionBranchedFrom": { "3": 1 } }""");

        await SendAsync(Of("P", 3, "a"));

        _bench.Stage.Should().Be("P V1/a > P V3/a");
    }

    [Fact]
    public async Task OneOfTheFirstVersion_IsBefore_AndTheNextVersionIsAfter()
    {
        _bench.Version("P", 1, "a", "b").Version("P", 2, "a", "b");

        await SendAsync(Of("P", 1, "b"));

        _bench.Stage.Should().Be("P V1/b > P V2/b");
    }

    [Fact]
    public async Task OneThatTheVersionBeforeDoesNotHave_IsLookedForInTheNext()
    {
        _bench.Version("P", 1, "a").Version("P", 2, "a", "b").Version("P", 3, "b_upscaled");

        await SendAsync(Of("P", 2, "b"));

        _bench.Stage.Should().Be("P V2/b > P V3/b_upscaled");
    }

    [Fact]
    public async Task OneThatNoOtherVersionHas_IsComparedInItsOwnFolder()
    {
        _bench.Version("P", 1, "a").Version("P", 2, "b", "b_edited", "c");

        await SendAsync(Of("P", 2, "b_edited"));

        _bench.Pairs.Should().Be("b>b_edited");
        _bench.Stage.Should().Be("P V2/b > P V2/b_edited");
    }

    [Theory]
    [InlineData("x", "x > one/x_edited", 0)]
    [InlineData("x_edited", "x > one/x_edited", 0)]
    [InlineData("x_edited_upscaled", "x_edited > one/x_edited_upscaled", 0)]
    [InlineData("x_upscaled2", "x > one/x_upscaled2", 0)]
    public async Task OneOfAFolder_BringsThePicturesItBelongsTo(string sent, string stage, int unpaired)
    {
        var folder = _bench.Folder("one", "x", "x_edited", "x_edited_upscaled", "x_upscaled2", "y");

        await SendAsync(Path.Combine(folder, sent + ".png"));

        _bench.Stage.Should().Be("one/" + stage);
        State.Unpaired.Should().Be(unpaired);
        State.IsPair.Should().BeTrue();
        State.Pairs.Should().OnlyContain(p => p.Before.Media.Name == sent + ".png" || p.After.Media.Name == sent + ".png");
    }

    [Fact]
    public async Task OneWithoutAPartner_WaitsForTheNextOne()
    {
        var folder = _bench.Folder("one", "x", "y", "z");

        await SendAsync(Path.Combine(folder, "y.png"));
        _bench.Stage.Should().Be("one/y > -");
        (State.After, State.ShowsAll).Should().Be((null, true));

        await SendAsync(Path.Combine(folder, "x.png"));
        _bench.Pairs.Should().Be("y>x");

        await SendAsync(Path.Combine(folder, "z.png"));
        _bench.Stage.Should().Be("one/z > -");
    }

    // It waits on the side the user put it on.
    [Fact]
    public async Task OneThatWaitsAsAfter_StaysThere_AndTheNextOneIsBefore()
    {
        var folder = _bench.Folder("one", "x", "y");
        await SendAsync(Path.Combine(folder, "x.png"));
        Session.Swap();
        _bench.Stage.Should().Be("- > one/x");

        await SendAsync(Path.Combine(folder, "y.png"));

        _bench.Stage.Should().Be("one/y > one/x");
    }

    [Fact]
    public async Task ASetThatIsSentAfterASwap_IsNotTurned()
    {
        await Session.ChooseFolderAsync(ComparerSide.Before, _bench.Folder("one", "x", "x_upscaled"));
        Session.Swap();
        _bench.Pairs.Should().Be("x_upscaled>x");

        var folder = _bench.Folder("two", "y", "y_upscaled");
        await SendAsync([.. Directory.GetFiles(folder)]);

        _bench.Pairs.Should().Be("y>y_upscaled");
    }

    [Fact]
    public async Task TheSameOneTwice_StillWaits()
    {
        var folder = _bench.Folder("one", "x");

        await SendAsync(Path.Combine(folder, "x.png"));
        await SendAsync(Path.Combine(folder, "x.png"));

        _bench.Stage.Should().Be("one/x > -");
        State.After.Should().BeNull();
    }

    [Fact]
    public async Task InSfwMode_AHiddenVersionIsNoPartner()
    {
        _bench.Mode.Mode = ContentMode.Sfw;
        _bench.Version("P", 1, "a").Version("P", 2, "a").Version("P", 3, "a");
        _bench.Files.Settings("P", """{ "VersionNsfwFlags": { "2": true } }""");
        await Session.ShowAsync();

        await SendAsync(Of("P", 3, "a"));

        _bench.Stage.Should().Be("P V1/a > P V3/a");
    }

    [Fact]
    public async Task DroppingOneOnAnEmptyComparer_FindsItsPartnerToo()
    {
        var folder = _bench.Folder("one", "x", "x_upscaled", "y");

        await Session.DropAsync(ComparerSide.Before, [Path.Combine(folder, "x.png")]);

        _bench.Pairs.Should().Be("x>x_upscaled");
    }

    // ---------- several ----------

    [Fact]
    public async Task Several_AreOneSet_AndReplaceWhatWasOpen()
    {
        _bench.Version("P", 1, "a", "b").Version("P", 2, "a", "b");
        await Session.ChooseDatasetAsync(ComparerSide.Before, "P");
        Session.ShowAllPictures(true);
        Session.Step(CompareStep.Last);
        var folder = _bench.Folder("one", "a", "a_upscaled", "b", "b_upscaled", "c");

        await SendAsync([.. Directory.GetFiles(folder)]);

        _bench.Pairs.Should().Be("a>a_upscaled, b>b_upscaled");
        _bench.Stage.Should().Be("one/a > one/a_upscaled");
        (State.Unpaired, State.ShowsAll).Should().Be((1, false));
        State.Before!.Source.Should().Be(State.After!.Source);
    }

    [Fact]
    public async Task Two_AreAPair_WhateverTheirNames()
    {
        var folder = _bench.Folder("one", "x", "y");
        File.SetLastWriteTimeUtc(Path.Combine(folder, "y.png"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        await SendAsync(Path.Combine(folder, "x.png"), Path.Combine(folder, "y.png"));

        _bench.Pairs.Should().Be("y>x");
    }

    [Fact]
    public async Task Videos_AreCounted_AlsoAfterALook()
    {
        var folder = _bench.Folder("one", "x", "x_upscaled");

        await Session.SendAsync([.. Directory.GetFiles(folder).Select(p => new SentPicture(ComparerBench.Media(p), false))], 2);
        State.Videos.Should().Be(2);

        ComparerBench.Picture(Path.Combine(folder, "x.png"));
        File.SetLastWriteTimeUtc(Path.Combine(folder, "x.png"), new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc));
        await Session.RefreshAsync();
        State.Videos.Should().Be(2);
    }

    [Fact]
    public async Task VideosAlone_ChangeNothing()
    {
        await Session.ChooseFolderAsync(ComparerSide.Before, _bench.Folder("one", "x", "x_upscaled"));

        await Session.SendAsync([], 3);

        State.Notice.Should().Be("The comparer takes pictures only.");
        _bench.Pairs.Should().Be("x>x_upscaled");
    }

    [Fact]
    public async Task PicturesThatAreGone_SaySo()
    {
        var folder = _bench.Folder("one", "x", "y");
        var sent = Directory.GetFiles(folder).Select(p => new SentPicture(ComparerBench.Media(p), false)).ToList();
        Directory.Delete(folder, recursive: true);

        await Session.SendAsync(sent, 0);

        State.IsEmpty.Should().BeTrue();
        State.Notice.Should().Be("These pictures are not there any more.");
    }

    [Fact]
    public async Task OneThatIsGone_IsCountedBesideTheOthers_AndNamedInTheLogOnly()
    {
        var folder = _bench.Folder("one", "x", "x_upscaled", "y");
        var sent = Directory.GetFiles(folder).Order().Select(p => new SentPicture(ComparerBench.Media(p), false)).ToList();
        File.Delete(Path.Combine(folder, "y.png"));

        await Session.SendAsync(sent, 0);
        (_bench.Pairs, State.NotRead).Should().Be(("x>x_upscaled", 1));
        _bench.Log.Log.Lines.Should().ContainSingle(e => e.Message == "Image Comparer: 1 file cannot be found or read").Which.Detail.Should().Contain("y.png");

        // It is said once, and it counts as long as it is so.
        await Session.RefreshAsync();
        State.NotRead.Should().Be(1);
        _bench.Log.Log.Lines.Count(e => e.Message.EndsWith("cannot be found or read", StringComparison.Ordinal)).Should().Be(1);
        ComparerBench.Picture(Path.Combine(folder, "y.png"));
        await Session.RefreshAsync();
        (State.NotRead, State.Pictures).Should().Be((0, 3));
    }

    [Fact]
    public async Task WhatTheUserUnblurredInTheGallery_IsNotBlurredHere()
    {
        _bench.Mode.Mode = ContentMode.Sfw;
        await Session.ShowAsync();
        var folder = _bench.Folder("one", "x", "x_upscaled", "y", "y_upscaled");

        await Session.SendAsync([.. Directory.GetFiles(folder).Order().Select(p => new SentPicture(ComparerBench.Media(p), Path.GetFileName(p)[0] == 'x'))], 0);
        await Support.Wait.Until(() => State.Knowledge.IsKnown, "the library's answer");

        State.Pairs.Select(p => p.IsBlurred).Should().Equal(false, true);
    }
}
