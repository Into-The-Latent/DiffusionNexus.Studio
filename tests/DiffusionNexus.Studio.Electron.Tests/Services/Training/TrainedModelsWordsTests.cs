using System.Net;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Training;

/// <summary>The words of <see cref="TrainedModels"/> are Civitai's: any other makes a folder and a filter of its own.</summary>
public class TrainedModelsWordsTests
{
    private sealed class NoNet : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task EveryWord_IsInStudiosOwnListOfCivitais()
    {
        var cache = Directory.CreateTempSubdirectory("studio-words-").FullName;
        try
        {
            using var http = new HttpClient(new NoNet());

            (await new CivitaiBaseModelCatalog(http, cache).GetBaseModelsAsync()).Should().Contain(TrainedModels.All);
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }
}
