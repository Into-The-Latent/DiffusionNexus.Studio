using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>The proof that the engine can write with a model: it describes Studio's test picture. At the end of an installation, and before another model is taken (#144).</summary>
internal sealed class TestCaption(IEngineProcess process, EngineCheck check, IGraphicsMemory memory, TimeProvider clock)
{
    private const string Instruction = "Describe this picture in one sentence.";

    // A chatty model writes a hundred. What is longer was cut off at the longest answer: thoughts, whose beginning and end nobody saw.
    private const int MostWords = 200;

    /// <summary>
    /// Starts the engine when it is off, and gives the card its memory back at the end. Throws <see cref="EngineProblemException"/> with <paramref name="failed"/> when
    /// there is no caption, and whatever the engine's connection throws. After a failure the caller stops the engine: with a model that hangs, unloading would wait for five
    /// minutes more.
    /// </summary>
    /// <param name="isFull">Told before the job begins: other programs hold the memory it needs.</param>
    /// <returns>What it wrote, and whether it hid that it thought before that.</returns>
    public async Task<(string Text, bool Thinks)> WriteAsync(ModelFiles files, string failed, Action<CardIsFull> isFull, ILogger log, CancellationToken ct)
    {
        using var work = process.Work();
        var client = await process.NeedAsync(ct).ConfigureAwait(false);

        // It is tried all the same: a card that is always this full would never get an engine. Asked only now: an engine that does not start has other reasons.
        if (check.LastCard?.Card is { } card && await memory.TooFullAsync(card, files, log, ct).ConfigureAwait(false) is { } full) isFull(full);

        var seed = (uint)Random.Shared.NextInt64(1L << 32);
        var answer = CaptionJob.Judge(await ComfyJobs.RunAsync(client, CaptionJob.Describe(CaptionJob.TestPicture, Instruction, seed, files), clock, ct).ConfigureAwait(false));

        // "…" is a text as well, and no caption.
        if (answer.Text is not { } text || !text.Any(char.IsLetter) || CaptionText.Words(text) > MostWords)
            throw new EngineProblemException(failed, string.Join('\n', new[] { answer.Error ?? answer.Text, process.LastLines }.OfType<string>()));

        try
        {
            await ComfyJobs.RunAsync(client, CaptionJob.Unload(), clock, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.Debug("The caption model could not be unloaded.", ex.Message);
        }

        return (text, answer.HidesThoughts);
    }
}
