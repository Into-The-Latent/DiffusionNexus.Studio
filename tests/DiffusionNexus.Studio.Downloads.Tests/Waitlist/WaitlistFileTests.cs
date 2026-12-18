using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Downloads.Waitlist;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Waitlist;

/// <summary>
/// The waitlist's own file (written whole or not at all) and the old app's list as it is read. Every file here is one the
/// test wrote itself in a temp folder; the old app's real list is never touched.
/// </summary>
public sealed class WaitlistFileTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-waitlist-{Guid.NewGuid():N}");

    public WaitlistFileTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string File1 => Path.Combine(_root, "waitlist.json");

    private static WaitlistEntry Full(int versionId = 3400000, WaitState state = WaitState.Waiting) => new(
        ModelId: 2833924, VersionId: versionId, ModelName: "Mihaila Krea", VersionName: "V3", BaseModel: "Krea 2", Category: "Character",
        FileName: "V3.safetensors", SizeBytes: 1048576, Sha256: "AABB", PictureUrl: "https://image.civitai.com/x/width=450/safe.jpeg",
        IsNsfw: true, AddedAt: Now.AddDays(-1), FreeAt: Now.AddDays(3), LastCheckedAt: Now.AddHours(-2), State: state,
        Note: "The creator published this file again as \"A — B\". Studio follows that one.");

    [Fact]
    public async Task Write_ThenRead_RoundTrips()
    {
        var document = new WaitlistDocument(
            [Full(1, WaitState.Waiting), Full(2, WaitState.Free), Full(3, WaitState.Paid), Full(4, WaitState.Gone), Full(5, WaitState.CheckFailed)],
            OldAppRead: true);

        await WaitlistFile.WriteAsync(File1, document, CancellationToken.None);
        var read = await WaitlistFile.ReadAsync(File1, CancellationToken.None);

        read!.OldAppRead.Should().BeTrue();
        read.Entries.Should().Equal(document.Entries);
        var root = JsonNode.Parse(File.ReadAllText(File1))!.AsObject();
        root["version"]!.GetValue<int>().Should().Be(1);
        root["entries"]![0]!["versionId"]!.GetValue<int>().Should().Be(1, "the file is camelCase");
    }

    [Fact]
    public async Task NoFile_IsNull()
    {
        (await WaitlistFile.ReadAsync(File1, CancellationToken.None)).Should().BeNull();
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("""{"version":2,"oldAppRead":true,"entries":[]}""")]
    [InlineData("""{"oldAppRead":true,"entries":[]}""")]
    [InlineData("""{"version":1,"oldAppRead":true}""")]
    [InlineData("""{"version":1,"oldAppRead":true,"entries":[null]}""")]
    [InlineData("[]")]
    public async Task AnUnreadableFile_Throws(string text)
    {
        File.WriteAllText(File1, text);

        var read = () => WaitlistFile.ReadAsync(File1, CancellationToken.None);

        await read.Should().ThrowAsync<InvalidDataException>();
    }

    [Theory]
    [InlineData("\"Ready\"")]
    [InlineData("7")]
    [InlineData("1")]
    public async Task AnUnknownState_Throws(string state)
    {
        await WaitlistFile.WriteAsync(File1, new WaitlistDocument([Full(1), Full(2)], true), CancellationToken.None);
        var root = JsonNode.Parse(File.ReadAllText(File1))!;
        root["entries"]![1]!["state"] = JsonNode.Parse(state);
        File.WriteAllText(File1, root.ToJsonString());

        var read = () => WaitlistFile.ReadAsync(File1, CancellationToken.None);

        // Never half a list: an entry this build cannot read makes the whole file unreadable.
        await read.Should().ThrowAsync<InvalidDataException>();
    }

    [Fact]
    public async Task Write_IsAtomic()
    {
        // Lists of different lengths, so a cut file would show as one that does not parse.
        var documents = Enumerable.Range(1, 6)
            .Select(n => new WaitlistDocument([.. Enumerable.Range(1, n * 7).Select(i => Full(i))], true))
            .ToList();
        await WaitlistFile.WriteAsync(File1, documents[0], CancellationToken.None);

        using var stop = new CancellationTokenSource();
        var reads = 0;
        var reader = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var read = await WaitlistFile.ReadAsync(File1, CancellationToken.None);
                    read.Should().NotBeNull();
                    documents.Select(d => d.Entries.Count).Should().Contain(read!.Entries.Count);
                    reads++;
                }
                catch (InvalidDataException ex) when (ex.InnerException is IOException or UnauthorizedAccessException)
                {
                    // The file was being replaced that moment and could not be opened: nothing was seen of it.
                }
            }
        });

        var writes = 0;
        for (var i = 0; i < 100; i++)
        {
            try
            {
                await WaitlistFile.WriteAsync(File1, documents[i % documents.Count], CancellationToken.None);
                writes++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The reader held the file while it was to be replaced: this write failed whole, and the old file stayed.
            }
        }

        await stop.CancelAsync();
        await reader;
        reads.Should().BePositive();
        writes.Should().BePositive();
        Directory.GetFiles(_root).Select(Path.GetFileName).Should().Equal("waitlist.json");
    }

    [Fact]
    public async Task TheFile_HoldsNoAddress()
    {
        await WaitlistFile.WriteAsync(File1, new WaitlistDocument([Full()], true), CancellationToken.None);

        var text = File.ReadAllText(File1);

        // The picture's is the only address: no download link, nothing with a token.
        text.Split("http").Length.Should().Be(2);
        text.Should().Contain("\"pictureUrl\": \"https://image.civitai.com/x/width=450/safe.jpeg\"");
        text.Should().NotContainAny("downloadUrl", "token", "key");
    }

    // ---- The old app's list ----

    private string OldFile => Path.Combine(_root, "old", "civitai-waitlist.json");

    // As the old app writes it (System.Text.Json defaults: PascalCase, the status as its name), one entry per status.
    private const string OldList = """
        [
          {"ModelId":11,"VersionId":101,"ModelName":"Waiting LoRA","VersionName":"v1","BaseModel":"Krea 2","Category":"Style","FileName":"w.safetensors",
           "DownloadUrl":"https://civitai.com/api/download/models/101","SizeDisplay":"1.0 MB","SizeBytes":1048576,"ExpectedSha256":"AAAA",
           "PreviewImageUrl":"https://image.civitai.com/x/101.jpeg","IsNsfw":false,"AddedAt":"2026-08-13T10:00:00+00:00",
           "EarlyAccessDeadline":"2026-12-20T10:00:00+00:00","LastCheckedAt":null,"Status":"Waiting","StatusDetail":null,"MovedNote":null},
          {"ModelId":12,"VersionId":102,"ModelName":"Available LoRA","VersionName":"v2","BaseModel":"","Category":"","FileName":"a.safetensors",
           "DownloadUrl":"","SizeDisplay":"","SizeBytes":0,"ExpectedSha256":null,"PreviewImageUrl":null,"IsNsfw":true,
           "AddedAt":"2026-08-14T10:00:00+00:00","EarlyAccessDeadline":null,"LastCheckedAt":"2026-08-15T10:00:00+00:00","Status":"Available",
           "StatusDetail":"This version is gone; the same file is now on Civitai as \"X — Y\".","MovedNote":"This version is gone; the same file is now on Civitai as \"X — Y\"."},
          {"ModelId":13,"VersionId":103,"ModelName":"Paid LoRA","VersionName":"v3","BaseModel":"Flux.1 D","Category":"Character","FileName":"p.safetensors",
           "DownloadUrl":"x","SizeDisplay":"2.0 MB","SizeBytes":2097152,"ExpectedSha256":"BBBB","PreviewImageUrl":null,"IsNsfw":false,
           "AddedAt":"2026-08-15T10:00:00+00:00","EarlyAccessDeadline":null,"LastCheckedAt":null,"Status":"PermanentlyPaid","StatusDetail":null,"MovedNote":null},
          {"ModelId":14,"VersionId":104,"ModelName":"Gone LoRA","VersionName":"v4","BaseModel":"Krea 2","Category":"Style","FileName":"g.safetensors",
           "DownloadUrl":"x","SizeDisplay":"","SizeBytes":0,"ExpectedSha256":null,"PreviewImageUrl":null,"IsNsfw":false,
           "AddedAt":"2026-08-16T10:00:00+00:00","EarlyAccessDeadline":null,"LastCheckedAt":null,"Status":"Unavailable",
           "StatusDetail":"The model version no longer exists on Civitai.","MovedNote":null},
          {"ModelId":15,"VersionId":105,"ModelName":"Failed LoRA","VersionName":"v5","BaseModel":"Krea 2","Category":"Style","FileName":"f.safetensors",
           "DownloadUrl":"x","SizeDisplay":"","SizeBytes":0,"ExpectedSha256":null,"PreviewImageUrl":null,"IsNsfw":false,
           "AddedAt":"2026-08-17T10:00:00+00:00","EarlyAccessDeadline":"2026-12-25T10:00:00+00:00","LastCheckedAt":null,"Status":"CheckFailed",
           "StatusDetail":"boom","MovedNote":null},
          {"ModelId":16,"VersionId":0,"ModelName":"No version","VersionName":"","BaseModel":"","Category":"","FileName":"",
           "DownloadUrl":"","SizeDisplay":"","SizeBytes":0,"ExpectedSha256":null,"PreviewImageUrl":null,"IsNsfw":false,
           "AddedAt":"2026-08-18T10:00:00+00:00","EarlyAccessDeadline":null,"LastCheckedAt":null,"Status":"Waiting","StatusDetail":null,"MovedNote":null}
        ]
        """;

    private void WriteOld(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OldFile)!);
        File.WriteAllText(OldFile, text);
    }

    [Fact]
    public async Task OldApp_MapsEveryField()
    {
        WriteOld(OldList);

        var entries = await WaitlistFile.ReadOldAppAsync(OldFile, CancellationToken.None);

        entries.Select(e => e.VersionId).Should().Equal([101, 102, 103, 104, 105], "an entry without a version id is left out");
        entries[0].Should().Be(new WaitlistEntry(
            11, 101, "Waiting LoRA", "v1", "Krea 2", "Style", "w.safetensors", 1048576, "AAAA", null, false,
            new DateTimeOffset(2026, 8, 13, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero), null,
            WaitState.Waiting, null));
        entries[1].Should().Be(new WaitlistEntry(
            12, 102, "Available LoRA", "v2", null, null, "a.safetensors", null, null, null, true,
            new DateTimeOffset(2026, 8, 14, 10, 0, 0, TimeSpan.Zero), null, new DateTimeOffset(2026, 8, 15, 10, 0, 0, TimeSpan.Zero),
            WaitState.Free, "This version is gone; the same file is now on Civitai as \"X — Y\"."));
        entries.Select(e => e.State).Should().Equal(WaitState.Waiting, WaitState.Free, WaitState.Paid, WaitState.Gone, WaitState.CheckFailed);
        entries[2].SizeBytes.Should().Be(2097152);
        entries[3].Note.Should().Be("The model version no longer exists on Civitai.", "MovedNote ?? StatusDetail");
        entries[4].Note.Should().Be("boom");
        entries[4].FreeAt.Should().Be(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task OldApp_KeepsAPicture_OnlyForAnEntryItMarksNsfw()
    {
        // Review round 1: the old app stored the version's first picture whatever its rating, and marked an entry NSFW only
        // for a page without any safe picture. A picture of an entry it calls safe may be an NSFW one.
        WriteOld("""
            [{"ModelId":1,"VersionId":11,"ModelName":"Safe","VersionName":"v1","PreviewImageUrl":"https://image.civitai.com/x/first.jpeg","IsNsfw":false,"Status":"Waiting"},
             {"ModelId":2,"VersionId":22,"ModelName":"Nsfw","VersionName":"v1","PreviewImageUrl":"https://image.civitai.com/x/nsfw.jpeg","IsNsfw":true,"Status":"Waiting"}]
            """);

        var entries = await WaitlistFile.ReadOldAppAsync(OldFile, CancellationToken.None);

        entries.Select(e => (e.VersionId, e.PictureUrl)).Should().Equal((11, (string?)null), (22, "https://image.civitai.com/x/nsfw.jpeg"));
    }

    [Fact]
    public async Task OldApp_Missing_IsEmpty()
    {
        (await WaitlistFile.ReadOldAppAsync(OldFile, CancellationToken.None)).Should().BeEmpty();
        Directory.Exists(Path.GetDirectoryName(OldFile)).Should().BeFalse("reading makes no folder");
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""[{"VersionId":"x"}]""")]
    public async Task OldApp_Unreadable_IsEmpty(string text)
    {
        WriteOld(text);

        (await WaitlistFile.ReadOldAppAsync(OldFile, CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task OldApp_IsNotChanged()
    {
        WriteOld(OldList);
        var written = new DateTime(2026, 8, 18, 10, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(OldFile, written);
        var bytes = File.ReadAllBytes(OldFile);

        await WaitlistFile.ReadOldAppAsync(OldFile, CancellationToken.None);

        File.ReadAllBytes(OldFile).Should().Equal(bytes);
        File.GetLastWriteTimeUtc(OldFile).Should().Be(written);
        Directory.GetFiles(Path.GetDirectoryName(OldFile)!).Should().HaveCount(1, "nothing is left beside it");
    }

    [Fact]
    public async Task OldApp_IsRead_WhileTheOldAppHoldsItOpenForWriting()
    {
        WriteOld(OldList);
        using var held = new FileStream(OldFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        (await WaitlistFile.ReadOldAppAsync(OldFile, CancellationToken.None)).Should().HaveCount(5);
    }
}
