using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Training;

/// <summary>A saved step of a training on its way into a LoRA folder.</summary>
public sealed class LoraCopyTests : IDisposable
{
    // The files get the PC's own time, and what is an hour old counts as forgotten: another day here would have one copy clear another one away.
    private static readonly DateTime Now = DateTime.UtcNow;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("studio-loras-");
    private readonly string _from;
    private readonly string _to;

    public LoraCopyTests() => (_from, _to) = (Directory.CreateDirectory(Path.Combine(_folder.FullName, "from")).FullName, Path.Combine(_folder.FullName, "loras", "Flux.1 D"));

    public void Dispose() => _folder.Delete(recursive: true);

    /// <summary>A file as AI-Toolkit saves it: a header that says how long it is, and the numbers.</summary>
    internal static byte[] Safetensors(byte fill = 1, int numbers = 64, int missing = 0, string metadata = """{"name":"x"}""")
    {
        var header = Encoding.UTF8.GetBytes($$$"""{"__metadata__":{{{metadata}}},"a":{"dtype":"U8","shape":[8],"data_offsets":[0,8]},"b":{"dtype":"U8","shape":[{{{numbers - 8}}}],"data_offsets":[8,{{{numbers}}}]}}""");
        var bytes = new byte[8 + header.Length + numbers - missing];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, header.Length);
        header.CopyTo(bytes, 8);
        bytes.AsSpan(8 + header.Length).Fill(fill);
        return bytes;
    }

    private string Source(string name, byte[] bytes, DateTime? written = null)
    {
        var path = Path.Combine(_from, name);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, written ?? Now.AddMinutes(-5));
        return path;
    }

    private SavedStep Step(params string[] files) => new(2500, files, []);

    private Task<LoraCopy> CopyAsync(SavedStep step, string name = "robot", string? picture = null, IProgress<FileProgress>? progress = null, CancellationToken ct = default) =>
        LoraCopy.MakeAsync(step, picture, _to, name, Now, progress, ct);

    private string[] There() => Directory.Exists(_to) ? [.. Directory.GetFileSystemEntries(_to).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal)] : [];

    [Fact]
    public async Task TheFileAndItsPicture_AreCopied_AndTheOriginalsStay()
    {
        var bytes = Safetensors();
        var (source, picture) = (Source("job_000002500.safetensors", bytes), Source("1__000002500_0.JPG", [1, 2, 3]));
        File.SetAttributes(source, FileAttributes.ReadOnly);

        var copy = await CopyAsync(Step(source), picture: picture);
        File.SetAttributes(source, FileAttributes.Normal);

        copy.Files.Should().Equal(new OwnLoraFile(Path.Combine(_to, "robot.safetensors"), Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length) { IsNew = true });
        copy.Picture.Should().Be(Path.Combine(_to, "robot.preview.jpg"));
        File.ReadAllBytes(copy.Files[0].Path).Should().Equal(bytes);
        new FileInfo(copy.Files[0].Path).IsReadOnly.Should().BeFalse();
        There().Should().Equal("robot.preview.jpg", "robot.safetensors");
        Directory.GetFiles(_from).Should().HaveCount(2);
    }

    [Fact]
    public async Task ThePairOfAModelWithHighAndLowNoise_KeepsItsEnds()
    {
        var copy = await CopyAsync(Step(Source("j_high_noise.safetensors", Safetensors(1)), Source("j_low_noise.safetensors", Safetensors(2))));

        copy.Files.Select(f => Path.GetFileName(f.Path)).Should().Equal("robot_high_noise.safetensors", "robot_low_noise.safetensors");
    }

    [Fact]
    public async Task AnotherFileOfThatName_IsNeverReplaced()
    {
        Directory.CreateDirectory(_to);
        File.WriteAllText(Path.Combine(_to, "ROBOT.safetensors"), "somebody's");
        File.WriteAllText(Path.Combine(_to, "robot_2.preview.png"), "of one that was deleted");

        var copy = await CopyAsync(Step(Source("j.safetensors", Safetensors())), picture: Source("p.png", [1]));

        Path.GetFileName(copy.Files[0].Path).Should().Be("robot_3.safetensors");
        File.ReadAllText(Path.Combine(_to, "ROBOT.safetensors")).Should().Be("somebody's");
        File.ReadAllText(Path.Combine(_to, "robot_2.preview.png")).Should().Be("of one that was deleted");
    }

    // The low half alone has the name already.
    [Fact]
    public async Task APair_StaysTogether()
    {
        Directory.CreateDirectory(_to);
        File.WriteAllText(Path.Combine(_to, "robot_low_noise.safetensors"), "x");

        var copy = await CopyAsync(Step(Source("j_high_noise.safetensors", Safetensors(1)), Source("j_low_noise.safetensors", Safetensors(2))));

        copy.Files.Select(f => Path.GetFileName(f.Path)).Should().Equal("robot_2_high_noise.safetensors", "robot_2_low_noise.safetensors");
    }

    [Fact]
    public async Task TheSameFile_IsThereAlready_AndIsNotTakenBackWithTheRest()
    {
        var (source, picture) = (Source("j.safetensors", Safetensors()), Source("p.png", [1]));
        var first = await CopyAsync(Step(source), picture: picture);

        var again = await CopyAsync(Step(source), picture: picture);
        again.TakeBack();

        again.Files.Should().Equal(first.Files.Select(f => f with { IsNew = false }));
        again.Picture.Should().Be(first.Picture);
        There().Should().Equal("robot.preview.png", "robot.safetensors");
    }

    // Review round 2: the picture that was chosen the second time was never taken, and the page said that it was.
    [Fact]
    public async Task TheSameFileWithAnotherPicture_GetsThatOneToo_AndReplacesNone()
    {
        var source = Source("j.safetensors", Safetensors());
        var (a, b) = (Source("a.png", [1]), Source("b.png", [2]));
        await CopyAsync(Step(source), picture: a);

        var again = await CopyAsync(Step(source), picture: b);

        File.ReadAllBytes(again.Picture!).Should().Equal(2);
        There().Should().Equal("robot.preview.png", "robot.preview_2.png", "robot.safetensors");
        (await CopyAsync(Step(source), picture: b)).Picture.Should().Be(again.Picture);
        Path.GetFileName((await CopyAsync(Step(source), picture: a)).Picture).Should().Be("robot.preview.png");
        Path.GetFileName((await CopyAsync(Step(source))).Picture).Should().Be("robot.preview.png");
        There().Should().HaveCount(3);

        again.TakeBack();
        There().Should().Equal("robot.preview.png", "robot.safetensors");
    }

    [Fact]
    public async Task TheSameFileThatHasNoPicture_GetsOne()
    {
        var source = Source("j.safetensors", Safetensors());
        await CopyAsync(Step(source));

        (await CopyAsync(Step(source), picture: Source("p.png", [1]))).Picture.Should().NotBeNull();
        var gone = await CopyAsync(Step(source), picture: Path.Combine(_from, "gone.png"));

        (gone.Picture, gone.PictureProblem).Should().Match<(string?, string?)>(c => c.Item1 == null && !string.IsNullOrEmpty(c.Item2));
        There().Should().Equal("robot.preview.png", "robot.safetensors");
    }

    // One was deleted by hand, or Studio was closed between the two.
    [Theory]
    [InlineData("robot_high_noise.safetensors")]
    [InlineData("robot_low_noise.safetensors")]
    public async Task OfAPair_OnlyTheMissingHalfIsPutBack(string gone)
    {
        var (step, picture) = (Step(Source("j_high_noise.safetensors", Safetensors(1)), Source("j_low_noise.safetensors", Safetensors(2))), Source("p.png", [1]));
        var first = await CopyAsync(step, picture: picture);
        File.Delete(Path.Combine(_to, gone));

        var again = await CopyAsync(step, picture: picture);

        again.Files.Select(f => f.Path).Should().Equal(first.Files.Select(f => f.Path));
        again.Files.Single(f => f.IsNew).Path.Should().EndWith(gone);
        again.TakeBack();
        There().Should().HaveCount(2).And.NotContain(gone);
    }

    // Another picture beside it is no reason for a second pair.
    [Fact]
    public async Task HalfAPair_IsPutBack_AlsoWithAnotherPicture()
    {
        var step = Step(Source("j_high_noise.safetensors", Safetensors(1)), Source("j_low_noise.safetensors", Safetensors(2)));
        var first = await CopyAsync(step, picture: Source("a.png", [1]));
        File.Delete(first.Files[1].Path);

        var again = await CopyAsync(step, picture: Source("b.png", [2]));

        again.Files.Select(f => f.Path).Should().Equal(first.Files.Select(f => f.Path));
        There().Should().Equal("robot.preview.png", "robot.preview_2.png", "robot_high_noise.safetensors", "robot_low_noise.safetensors");
    }

    // The preview is this LoRA's own: the same picture lies beside AI-Toolkit's file.
    [Fact]
    public async Task ALoraWhoseFileAloneWasDeleted_GetsItsNameBack()
    {
        var (source, picture) = (Source("j.safetensors", Safetensors()), Source("p.png", [1]));
        await CopyAsync(Step(source), picture: picture);
        File.Delete(Path.Combine(_to, "robot.safetensors"));

        (await CopyAsync(Step(source), picture: picture)).Files.Single().Path.Should().EndWith("robot.safetensors");

        There().Should().Equal("robot.preview.png", "robot.safetensors");
    }

    [Fact]
    public async Task ACancelAtTheVeryEndOfTheCopy_LeavesNothing()
    {
        using var cancel = new CancellationTokenSource();
        var told = new Told(p => { if (p.Done == 100) cancel.Cancel(); });

        await FluentActions.Invoking(() => CopyAsync(Step(Source("j.safetensors", Safetensors())), progress: told, ct: cancel.Token)).Should().ThrowAsync<OperationCanceledException>();

        There().Should().BeEmpty();
    }

    [Fact]
    public async Task TakingItBack_LeavesNothing()
    {
        var copy = await CopyAsync(Step(Source("j.safetensors", Safetensors())), picture: Source("p.png", [1]));

        copy.TakeBack();

        There().Should().BeEmpty();
    }

    // It is written in place, so for a moment there is half of it.
    [Fact]
    public async Task HalfAFile_IsNotTaken()
    {
        foreach (var bytes in new[] { Safetensors(missing: 1), [], new byte[] { 1, 2, 3 }, [255, 255, 255, 255, 255, 255, 255, 255, 1], "\u0002\0\0\0\0\0\0\0[]"u8.ToArray(), "\u0005\0\0\0\0\0\0\0{\"a\":"u8.ToArray() })
            await FluentActions.Invoking(() => CopyAsync(Step(Source("j.safetensors", bytes)))).Should().ThrowAsync<DatasetFileException>().WithMessage("*not whole*");

        There().Should().BeEmpty();
    }

    [Fact]
    public async Task AFileOfThisMoment_IsNotTakenYet() =>
        await FluentActions.Invoking(() => CopyAsync(Step(Source("j.safetensors", Safetensors(), Now.AddSeconds(-3))))).Should().ThrowAsync<DatasetFileException>().WithMessage("*only a moment ago*");

    [Fact]
    public async Task AFileThatChangesMeanwhile_IsNotTaken()
    {
        var source = Source("j.safetensors", Safetensors());

        await FluentActions.Invoking(() => CopyAsync(Step(source), progress: new Told(_ => File.SetLastWriteTimeUtc(source, Now.AddMinutes(-1))))).Should().ThrowAsync<DatasetFileException>().WithMessage("*was changed*");

        There().Should().BeEmpty();
    }

    // AI-Toolkit keeps only the newest ones.
    [Fact]
    public async Task AFileThatIsGone_IsSaid()
    {
        await FluentActions.Invoking(() => CopyAsync(Step(Path.Combine(_from, "gone.safetensors")))).Should().ThrowAsync<DatasetFileException>().WithMessage("*not there any more*");

        There().Should().BeEmpty();
    }

    [Fact]
    public async Task ACancel_LeavesNothing()
    {
        using var cancel = new CancellationTokenSource();
        var step = Step(Source("j_high_noise.safetensors", Safetensors(1)), Source("j_low_noise.safetensors", Safetensors(2)));

        await FluentActions.Invoking(() => CopyAsync(step, progress: new Told(_ => cancel.Cancel()), ct: cancel.Token)).Should().ThrowAsync<OperationCanceledException>();

        There().Should().BeEmpty();
    }

    // The LoRA is what counts.
    [Fact]
    public async Task APictureThatCannotBeCopied_IsLeftOut()
    {
        var copy = await CopyAsync(Step(Source("j.safetensors", Safetensors())), picture: Path.Combine(_from, "gone.png"));

        (copy.Picture, copy.PictureProblem).Should().Match<(string?, string?)>(c => c.Item1 == null && !string.IsNullOrEmpty(c.Item2));
        There().Should().Equal("robot.safetensors");
    }

    // Studio is killed when its window closes: the copy it was making is left then, and it is gigabytes at times.
    [Fact]
    public async Task WhatAnEarlierStudioLeftBehind_IsClearedAway()
    {
        Directory.CreateDirectory(_to);
        foreach (var (name, minutes) in new[] { (".studio-old.part", 61), (".studio-running.part", 59), ("their.part", 600), (".studio-note.txt", 600) })
        {
            File.WriteAllText(Path.Combine(_to, name), "x");
            File.SetLastWriteTimeUtc(Path.Combine(_to, name), Now.AddMinutes(-minutes));
        }

        await CopyAsync(Step(Source("j.safetensors", Safetensors())));

        There().Should().BeEquivalentTo(".studio-running.part", "their.part", ".studio-note.txt", "robot.safetensors");
    }

    // The second name is a folder's: nobody expects that, and half a pair must not stay.
    [Fact]
    public async Task APairThatCannotBePutInPlace_LeavesNothing()
    {
        Directory.CreateDirectory(Path.Combine(_to, "robot_low_noise.safetensors"));

        await FluentActions.Invoking(() => CopyAsync(Step(Source("j_high_noise.safetensors", Safetensors(1)), Source("j_low_noise.safetensors", Safetensors(2))))).Should().ThrowAsync<DatasetFileException>();

        There().Should().Equal("robot_low_noise.safetensors");
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("a/b")]
    [InlineData("robot.")]
    public async Task ANameThatIsNone_IsRefused(string name) =>
        await FluentActions.Invoking(() => CopyAsync(Step(Source("j.safetensors", Safetensors())), name)).Should().ThrowAsync<DatasetFileException>();

    [Fact]
    public async Task AFolderThatCannotBeMade_IsSaid()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "loras"), "a file");

        await FluentActions.Invoking(() => CopyAsync(Step(Source("j.safetensors", Safetensors())))).Should().ThrowAsync<DatasetFileException>().WithMessage("*could not be copied*");
    }

    [Fact]
    public async Task ManyAtOnce_EachGetsItsOwnName()
    {
        var sources = Enumerable.Range(1, 8).Select(i => Source($"j{i}.safetensors", Safetensors((byte)i))).ToList();

        var copies = await Task.WhenAll(sources.Select(s => Task.Run(() => CopyAsync(Step(s)))));

        copies.Select(c => c.Files[0].Path).Should().OnlyHaveUniqueItems();
        There().Should().HaveCount(8);
    }

    private sealed class Told(Action<FileProgress> tell) : IProgress<FileProgress>
    {
        public void Report(FileProgress value) => tell(value);
    }
}
