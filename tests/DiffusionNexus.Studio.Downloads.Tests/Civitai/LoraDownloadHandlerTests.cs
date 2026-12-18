using System.Text.Json;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Civitai;
using FluentAssertions;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Civitai.CivitaiFixtures;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>The LoRA handler: a file that arrived goes into the library, with the path it got.</summary>
public sealed class LoraDownloadHandlerTests
{
    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IStudioDatabase> _database = new();
    private DatabaseStatus _status = DatabaseStatus.Ready;

    public LoraDownloadHandlerTests() => _database.SetupGet(d => d.Status).Returns(() => _status);

    private LoraDownloadHandler Handler() => new(_library.Object, _database.Object) { OpeningWait = TimeSpan.FromSeconds(5) };

    private static DownloadJob Job(string? payload)
    {
        var request = new DownloadRequest
        {
            Key = $"civitai:file:{V1File}",
            Title = "Mihaila Krea",
            Detail = "V1 · Krea 2",
            Kind = DownloadKind.Lora,
            Url = "https://civitai.com/api/download/models/3198110",
            FileName = "Mihaila Krea V1.safetensors",
            TargetDirectory = @"X:\Fixture\Loras",
            AskedBy = "a link",
            Payload = payload,
        };
        return new DownloadJob(Guid.NewGuid(), request, DownloadState.Running, 0, null, 0, DownloadFailureKind.None, null, null, DateTimeOffset.UtcNow, null);
    }

    private static string Payload() =>
        JsonSerializer.Serialize(CivitaiLoraMapper.ToLora(Model(), Model().ModelVersions.Single(v => v.Id == V1)));

    [Fact]
    public async Task Handler_AddsToTheLibrary_WithThePath()
    {
        LoraToAdd? added = null;
        _library.Setup(l => l.AddDownloadedAsync(It.IsAny<LoraToAdd>(), It.IsAny<CancellationToken>()))
            .Callback<LoraToAdd, CancellationToken>((lora, _) => added = lora)
            .Returns(Task.CompletedTask);

        var answer = await Handler().ArrivedAsync(Job(Payload()), @"X:\Fixture\Loras\Mihaila Krea V1_3198110.safetensors", V1Sha, CancellationToken.None);

        answer.Should().BeNull();
        added!.File.LocalPath.Should().Be(@"X:\Fixture\Loras\Mihaila Krea V1_3198110.safetensors");
        added.Version.CivitaiVersionId.Should().Be(V1);
        added.Model.Name.Should().Be("Mihaila Krea");
    }

    [Fact]
    public async Task Handler_LibraryRefuses_SaysSo_AndTriesAgainAtTheNextStart()
    {
        _library.SetupSequence(l => l.AddDownloadedAsync(It.IsAny<LoraToAdd>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Studio's library could not be opened: the file is locked."))
            .Returns(Task.CompletedTask);
        var handler = Handler();

        var first = await handler.ArrivedAsync(Job(Payload()), @"X:\Fixture\Loras\a.safetensors", V1Sha, CancellationToken.None);
        // A sentence makes the queue hand the job over again at its next start (DownloadQueueTests); then it goes in.
        var second = await handler.ArrivedAsync(Job(Payload()), @"X:\Fixture\Loras\a.safetensors", V1Sha, CancellationToken.None);

        first.Should().Be("The file is saved, but Studio could not add it to the library: Studio's library could not be opened: the file is locked.");
        second.Should().BeNull();
        _library.Verify(l => l.AddDownloadedAsync(It.IsAny<LoraToAdd>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Handler_WaitsWhileTheLibraryOpens()
    {
        _status = DatabaseStatus.Opening;
        var handler = Handler();

        var arrived = handler.ArrivedAsync(Job(Payload()), @"X:\Fixture\Loras\a.safetensors", V1Sha, CancellationToken.None);
        await Task.Delay(50);
        _library.Verify(l => l.AddDownloadedAsync(It.IsAny<LoraToAdd>(), It.IsAny<CancellationToken>()), Times.Never);

        _status = DatabaseStatus.Ready;
        _database.Raise(d => d.Changed += null);

        (await arrived).Should().BeNull();
        _library.Verify(l => l.AddDownloadedAsync(It.IsAny<LoraToAdd>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handler_WithoutDetails_SaysSo()
    {
        var answer = await Handler().ArrivedAsync(Job(null), @"X:\Fixture\Loras\a.safetensors", V1Sha, CancellationToken.None);

        answer.Should().Be("The file is saved, but Studio could not add it to the library: the download carried no details.");
    }
}
