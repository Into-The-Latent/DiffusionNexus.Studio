using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Models;

/// <summary>A model's file in the queue (#46): it ends done with the handlers the app registers, and never asks the library.</summary>
public sealed class ModelDownloadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-models-{Guid.NewGuid():N}");
    private readonly FakeTransport _transport = new();
    private readonly Mock<ILoraLibrary> _library = new(MockBehavior.Strict);
    private readonly Mock<IStudioDatabase> _database = new(MockBehavior.Strict);
    private DownloadQueue? _queue;

    public ModelDownloadTests() => Directory.CreateDirectory(Path.Combine(_root, "models", "vae"));

    public void Dispose()
    {
        _queue?.Dispose();
        DiskUnderLockGuard.AssertNone();
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>The handlers as the app's container registers them.</summary>
    private IReadOnlyList<IDownloadKindHandler> RegisteredHandlers()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_library.Object);
        services.AddSingleton(_database.Object);
        services.AddStudioDownloads();
        return [.. services.BuildServiceProvider().GetServices<IDownloadKindHandler>()];
    }

    [Fact]
    public void EveryKind_HasAHandler()
    {
        RegisteredHandlers().Select(h => h.Kind).Should().BeEquivalentTo(Enum.GetValues<DownloadKind>());
    }

    [Fact]
    public async Task AModelJob_EndsDone_WithoutALibraryCall()
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: false));
        _queue = new DownloadQueue(_transport, settings.Object, new FakeKeys(), RegisteredHandlers(), new DownloadsOptions(Path.Combine(_root, "downloads.json"))
        {
            FreeSpace = _ => long.MaxValue / 4,
            Reachable = _ => true,
        });
        await _queue.StartAsync();

        await _queue.AddAsync([new DownloadRequest
        {
            Key = "civitai:file:7",
            Title = "Flux VAE",
            Detail = "v1 · Flux.1 D",
            Kind = DownloadKind.Vae,
            Url = "https://civitai.com/api/download/models/7",
            Auth = DownloadAuth.Civitai,
            FileName = "ae.safetensors",
            TargetDirectory = Path.Combine(_root, "models", "vae"),
            AskedBy = "Browse",
        }]);
        (await _transport.FetchNumberAsync(1)).Complete();

        await Wait.Until(() => _queue.Current.Jobs.Single().State == DownloadState.Done, "the job to be done");
        var job = _queue.Current.Jobs.Single();
        job.Message.Should().BeNull();
        job.HandOverOpen.Should().BeFalse();
        job.FinalPath.Should().Be(Path.Combine(_root, "models", "vae", "ae.safetensors"));
        _library.VerifyNoOtherCalls();
        _database.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AHuggingFaceTransfer_Refused_FailsWithHuggingFacesSentence()
    {
        // Review Focus 3 (review round 1 of #46): a key is set, and the transfer is answered 403.
        var keys = new FakeKeys { HuggingFace = "hf_fixturekeynotarealone" };
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: false));
        _queue = new DownloadQueue(_transport, settings.Object, keys, RegisteredHandlers(), new DownloadsOptions(Path.Combine(_root, "downloads.json"))
        {
            FreeSpace = _ => long.MaxValue / 4,
            Reachable = _ => true,
        });
        await _queue.StartAsync();

        await _queue.AddAsync([new DownloadRequest
        {
            Key = "hf:black-forest-labs/FLUX.1-dev@main:ae.safetensors",
            Title = "ae.safetensors",
            Detail = "black-forest-labs/FLUX.1-dev · Hugging Face",
            Kind = DownloadKind.Vae,
            Url = "https://huggingface.co/black-forest-labs/FLUX.1-dev/resolve/main/ae.safetensors?download=true",
            Auth = DownloadAuth.HuggingFace,
            FileName = "ae.safetensors",
            TargetDirectory = Path.Combine(_root, "models", "vae"),
            AskedBy = "a link",
        }]);
        var fetch = await _transport.FetchNumberAsync(1);
        fetch.Request.BearerToken.Should().Be("hf_fixturekeynotarealone", "the transfer gets the Hugging Face key");
        fetch.Fail(status: 403);

        await Wait.Until(() => _queue.Current.Jobs.Single().State == DownloadState.Failed, "the job to fail");
        var job = _queue.Current.Jobs.Single();
        job.Failure.Should().Be(DownloadFailureKind.Refused);
        job.Message.Should().Be("Hugging Face refused this download. The model may need you to accept its terms on its page.");
    }
}
