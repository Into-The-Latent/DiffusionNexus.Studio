using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Civitai.Training;

/// <summary>
/// The body of a price request (#182), in the form Civitai's own website sends. Three things stay out of it on purpose:
/// <list type="bullet">
/// <item><c>externalId</c>: Civitai remembers it, and answers the real training with the price request then, so that it never begins.</item>
/// <item><c>resolution</c>: changes the price, and Civitai knows the right one for each base model.</item>
/// <item>Everything of the user's. The set is a placeholder with the right number of pictures, the prompts are placeholders too.</item>
/// </list>
/// </summary>
internal static class PriceRequest
{
    // Civitai's own website asks with both of these.
    private const string NoSet = "https://fake", SamplePrompt = "sample prompt";

    public static string Body(TrainingRun run, BuzzKind kind)
    {
        ArgumentNullException.ThrowIfNull(run);

        var of = run.Base;
        var input = new JsonObject { ["engine"] = "ai-toolkit", ["ecosystem"] = of.Ecosystem };
        if (of.Model is not null) input["model"] = of.Model;
        if (of.Variant is not null) input["modelVariant"] = of.Variant;
        input["trainingData"] = new JsonObject { ["type"] = "zip", ["sourceUrl"] = NoSet, ["count"] = Math.Clamp(run.Pictures, 1, TrainingRun.MostPictures) };

        // A licence fee is priced only when there is at least one.
        input["samples"] = new JsonObject { ["prompts"] = new JsonArray([.. Enumerable.Repeat(SamplePrompt, Math.Max(1, run.Prompts)).Select(p => JsonValue.Create(p))]) };

        // Always both: with the saved LoRAs alone Civitai works out the steps from the number of pictures.
        input["steps"] = run.Steps;
        input["epochs"] = run.Saved;
        input["batchSize"] = run.Batch;
        input["lr"] = run.LearningRate;
        input["textEncoderLr"] = of.TextEncoderRate;
        input["trainTextEncoder"] = of.TextEncoderRate > 0;
        input["lrScheduler"] = of.Scheduler;
        input["optimizerType"] = of.Optimizer;
        input["networkDim"] = run.Dim;
        input["networkAlpha"] = run.Alpha;
        input["noiseOffset"] = of.NoiseOffset;

        return new JsonObject
        {
            ["steps"] = new JsonArray(new JsonObject { ["$type"] = "training", ["priority"] = "normal", ["input"] = input }),
            ["currencies"] = new JsonArray(Currency(kind)),

            // Else Civitai may move a training that waits into a faster and dearer queue by itself.
            ["upgradeMode"] = "manual",
        }.ToJsonString(Plain);
    }

    private static string Currency(BuzzKind kind) => kind switch
    {
        BuzzKind.Blue => "blue",
        BuzzKind.Green => "green",
        BuzzKind.Yellow => "yellow",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static readonly JsonSerializerOptions Plain = new();
}
