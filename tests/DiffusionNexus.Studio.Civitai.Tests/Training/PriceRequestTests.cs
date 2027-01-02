using System.Text.Json;
using DiffusionNexus.Studio.Civitai.Training;
using FluentAssertions;

namespace DiffusionNexus.Studio.Civitai.Tests.Training;

/// <summary>What goes to Civitai for a price (#182): numbers and the table's own words, and nothing of the user's.</summary>
public sealed class PriceRequestTests
{
    public static TheoryData<string> Bases => [.. TrainingBases.All.Select(b => b.Id)];

    private static TrainingBase Base(string id) => TrainingBases.Of(id)!;

    private static JsonElement Body(TrainingRun run, BuzzKind kind = BuzzKind.Blue) => JsonDocument.Parse(PriceRequest.Body(run, kind)).RootElement;

    private static JsonElement Input(TrainingRun run) => Body(run).GetProperty("steps")[0].GetProperty("input");

    private static IEnumerable<string> Names(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => Names(p.Value).Prepend(p.Name)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Names),
        _ => [],
    };

    [Fact]
    public void TheWholeBody()
    {
        var run = new TrainingRun(Base("illustrious"), 2000, 10, 0.0005, 32, 4, 57, 2);

        const string expected = """
            {
              "steps": [{
                "$type": "training", "priority": "normal",
                "input": {
                  "engine": "ai-toolkit", "ecosystem": "sdxl", "model": "urn:air:sdxl:checkpoint:civitai:795765@889818",
                  "trainingData": { "type": "zip", "sourceUrl": "https://fake", "count": 57 },
                  "samples": { "prompts": ["sample prompt", "sample prompt"] },
                  "steps": 2000, "epochs": 10, "batchSize": 4, "lr": 0.0005, "textEncoderLr": 0.00005, "trainTextEncoder": true,
                  "lrScheduler": "cosine", "optimizerType": "adafactor", "networkDim": 32, "networkAlpha": 32, "noiseOffset": 0.1
                }
              }],
              "currencies": ["green"],
              "upgradeMode": "manual"
            }
            """;

        var body = PriceRequest.Body(run, BuzzKind.Green);
        JsonElement.DeepEquals(JsonDocument.Parse(body).RootElement, JsonDocument.Parse(expected).RootElement).Should().BeTrue(body);
    }

    [Theory]
    [MemberData(nameof(Bases))]
    public void NoBase_SendsWhatMustNotBeSent(string id)
    {
        foreach (var kind in Enum.GetValues<BuzzKind>())
        {
            var body = Body(TrainingRun.Of(Base(id), 1500, 30, 1), kind);

            Names(body).Should().NotContain(["externalId", "resolution", "tags", "metadata", "allowMatureContent", "triggerWord", "loraName", "negativePrompt"]);
            Names(body).Should().Contain(["steps", "epochs"], "without the steps the saved LoRAs would say how long it learns");
            body.GetProperty("currencies").EnumerateArray().Select(c => c.GetString()).Should().Equal(kind.ToString().ToLowerInvariant());
            body.GetProperty("upgradeMode").GetString().Should().Be("manual", "Civitai would raise the price of a training that waits, by itself");
        }
    }

    [Fact]
    public void WhatBelongsToOneFamily_NamesItsOwnCheckpoint()
    {
        var old = TrainingBases.All.Where(b => b.Ecosystem is "sdxl" or "sd1").ToList();

        old.Select(b => b.Id).Should().BeEquivalentTo("illustrious", "pony", "sdxl", "noobai", "sd15");
        old.Select(b => b.Model).Should().OnlyHaveUniqueItems("without it all of them would be trained on plain SDXL").And.NotContainNulls();
        old.Should().OnlyContain(b => b.Model!.StartsWith($"urn:air:{b.Ecosystem}:checkpoint:civitai:", StringComparison.Ordinal));
        TrainingBases.All.Except(old).Should().OnlyContain(b => b.Model == null);
    }

    [Theory]
    [InlineData("z-image-turbo", "zimageturbo", null)]
    [InlineData("klein-4b", "flux2klein", "4b")]
    [InlineData("klein-9b", "flux2klein", "9b")]
    [InlineData("flux1-dev", "flux1", "dev")]
    public void TheNewerOnes_NameTheirVariant(string id, string ecosystem, string? variant)
    {
        var input = Input(TrainingRun.Of(Base(id), 2000, 20, 1));

        input.GetProperty("ecosystem").GetString().Should().Be(ecosystem);
        (input.TryGetProperty("modelVariant", out var is_) ? is_.GetString() : null).Should().Be(variant);
        input.TryGetProperty("model", out _).Should().BeFalse();
        input.GetProperty("trainTextEncoder").GetBoolean().Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(Bases))]
    public void EachBase_BeginsWithNumbersCivitaiTakes(string id)
    {
        var of = Base(id);

        of.Saved.Should().BeInRange(1, TrainingRun.MostSaved);
        of.Dim.Should().BeInRange(1, TrainingRun.MostDim);
        of.Alpha.Should().BeInRange(1, of.Dim);
        of.Batch.Should().BeInRange(1, of.MostBatch);
        of.LearningRate.Should().BeInRange(0.000001, 0.01);
        of.Name.Should().NotBeNullOrWhiteSpace();
        of.Family.Should().BeOneOf("SDXL family", "Newer models");
        of.Labels.Should().Be(of.Family == "SDXL family" ? LabelKind.Tags : LabelKind.Sentences);
    }

    [Theory]
    [InlineData(32, 16)]
    [InlineData(64, 32)]
    [InlineData(1, 1)]
    public void AnotherSize_KeepsTheBasesShareOfAlpha(int dim, int alpha) =>
        Input(TrainingRun.Of(Base("flux1-dev"), 2000, 20, 1) with { Dim = dim }).GetProperty("networkAlpha").GetInt32().Should().Be(alpha);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(1000, 1000)]
    [InlineData(1001, 1000)]
    public void TheNumberOfPictures_IsOneCivitaiTakes(int pictures, int sent) =>
        Input(TrainingRun.Of(Base("sdxl"), 2000, pictures, 1)).GetProperty("trainingData").GetProperty("count").GetInt32().Should().Be(sent);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 3)]
    public void ThereIsAlwaysATestPrompt_AndNeverTheUsers(int prompts, int sent)
    {
        var said = Input(TrainingRun.Of(Base("sdxl"), 2000, 20, prompts)).GetProperty("samples").GetProperty("prompts").EnumerateArray().Select(p => p.GetString()).ToList();

        said.Should().HaveCount(sent, "Civitai prices a licence fee only when there is a test picture").And.OnlyContain(p => p == "sample prompt");
    }

    [Fact]
    public void ARun_HoldsNothingButNumbersAndARowOfTheTable() =>
        // Whoever adds a text here opens the way for a name or a caption into a price request.
        typeof(TrainingRun).GetProperties().Where(p => !p.GetMethod!.IsStatic).Select(p => p.PropertyType).Distinct()
            .Should().BeEquivalentTo([typeof(TrainingBase), typeof(int), typeof(double)]);
}
