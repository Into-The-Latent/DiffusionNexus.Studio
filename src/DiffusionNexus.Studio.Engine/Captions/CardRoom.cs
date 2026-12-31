using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine.Captions;

/// <summary>Whether the caption model has room on the card beside what other programs hold (#117): asked before a run, a try and the test caption.</summary>
internal static class CardRoom
{
    // What the engine needs beside the model's two files. Measured on 2026-12-28 with the largest model and the largest picture: 1.3 GB, 0.5 GB of it ComfyUI itself.
    internal const long BesideTheModel = 3L << 29;

    /// <summary>Tells the log when there is too little, with who holds it.</summary>
    /// <returns>Null: there is room, or nobody knows.</returns>
    public static async Task<CardIsFull?> TooFullAsync(this IGraphicsMemory memory, GraphicsCard card, ModelFiles files, ILogger log, CancellationToken ct)
    {
        if (await memory.LookAsync(card, ct).ConfigureAwait(false) is not { } now)
        {
            log.Info("Nobody knows how much memory of the graphics card is free");
            return null;
        }

        // What the engine holds since its start is a part of what it needs.
        var all = Length(files.Model) + Length(files.Projector) + BesideTheModel;
        var needed = all - now.EngineBytes;
        if (now.FreeBytes >= needed) return null;

        if (all > card.MemoryBytes)
        {
            log.Warning($"The model is larger than the graphics card ({SizeText.Of(card.MemoryBytes)}, about {SizeText.Of(all)} needed)");
            return new CardIsFull(all, now) { TooSmallCardBytes = card.MemoryBytes };
        }

        log.Warning($"The graphics card is nearly full ({SizeText.Of(now.FreeBytes)} free, about {SizeText.Of(needed)} needed)",
            LogText.List(now.Programs.Select(p => $"{p.Program}: {SizeText.Of(p.Bytes)}")));
        return new CardIsFull(needed, now);

        static long Length(string file) => new FileInfo(file) is { Exists: true } it ? it.Length : 0;
    }
}
