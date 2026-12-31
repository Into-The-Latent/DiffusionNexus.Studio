using System.Diagnostics;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Engine;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>
/// Can the engine's vision model tell a wrong caption from a good one? The trial that part 4 of the dataset check begins with. Opt-in: <c>STUDIO_TESTS_ENGINE</c> names the folder of an engine
/// that is installed, <c>STUDIO_TESTS_CHECK_SETS</c> one with copies of datasets. It starts the real engine and fills the graphics card for about a quarter of an hour. It changes neither the engine nor the
/// sets, and prints numbers alone.
/// </summary>
public sealed class SecondOpinionTrial(ITestOutputHelper output)
{
    private const string Engine = "STUDIO_TESTS_ENGINE", Sets = "STUDIO_TESTS_CHECK_SETS";

    /// <summary>So many good captions, and as many wrong ones of each kind at most.</summary>
    private const int Most = 100;

    private const int LongSide = 1280;

    private enum Kind
    {
        Own,
        Neighbour,
        Further,
        Colour
    }

    private sealed record Question(Kind Kind, DatasetMedia Media, string Caption, string Trigger);

    [TrialFact]
    public async Task The_engines_model_finds_wrong_captions_and_leaves_good_ones_alone()
    {
        var folder = Environment.GetEnvironmentVariable(Engine)!;
        var note = EngineNote.Read(folder);
        var model = note?.ModelFiles;
        model.Should().NotBeNull("there has to be an engine of Studio's");
        var questions = Questions(Environment.GetEnvironmentVariable(Sets)!);
        output.WriteLine($"{note!.ModelName}, {questions.Count} questions");

        var input = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dn-studio-trial", Guid.NewGuid().ToString("N"))).FullName;
        using var children = new ChildProcesses();
        var programs = new ProgramRunner(children);
        using var process = new EngineProcess(children, TimeProvider.System, NullLogger<EngineProcess>.Instance);
        try
        {
            var cards = await new GraphicsCards(programs).LookAsync(CancellationToken.None);
            var card = CardVerdict.Of(cards);
            card.Problem.Should().BeNull();
            (await new GraphicsMemory(programs, isEngine: children.Holds).TooFullAsync(card.Card!, model!, NullLogger.Instance, CancellationToken.None)).Should().BeNull("the card has to have room for the model");

            process.Use(new EngineStart(EngineFolder.Python(folder), EngineFolder.Comfy(folder), input, card.Card!.Index, cards.Nvidia.Count));
            using var work = process.Work();
            var client = await process.NeedAsync(CancellationToken.None);
            var pictures = new EnginePictures();
            var answers = new List<(Question Question, CaptionOpinion? Opinion)>();
            var watch = new Stopwatch();
            foreach (var question in questions)
            {
                var copy = Path.Combine(input, $"studio-{answers.Count}.png");
                (await pictures.CopyAsync(question.Media, copy, LongSide, CancellationToken.None)).Should().BeTrue();

                // The first one loads the model.
                if (answers.Count == 1) watch.Start();
                var job = CaptionJob.Describe(Path.GetFileName(copy), CaptionQuestion.Of(question.Caption, question.Trigger), (uint)Random.Shared.NextInt64(1L << 32), model!);
                var answer = CaptionJob.Judge(await ComfyJobs.RunAsync(client, job, TimeProvider.System, CancellationToken.None));
                answers.Add((question, CaptionQuestion.Read(answer.Text, question.Caption)));
                File.Delete(copy);
            }

            Tell(answers, watch.Elapsed.TotalSeconds / Math.Max(1, answers.Count - 1));
        }
        finally
        {
            await process.StopAsync(StopReason.ByUser);
            Directory.Delete(input, recursive: true);
        }
    }

    private void Tell(List<(Question Question, CaptionOpinion? Opinion)> answers, double seconds)
    {
        output.WriteLine($"{seconds:F1} s for each");
        output.WriteLine($"{"",-10} {"asked",6} {"unclear",8} {"does not fit",13} {"fits, but words are wrong",26}");
        foreach (var kind in answers.GroupBy(a => a.Question.Kind).OrderBy(g => g.Key))
        {
            output.WriteLine($"{kind.Key,-10} {kind.Count(),6} {kind.Count(a => a.Opinion is null),8} {kind.Count(a => a.Opinion is { Fits: false }),13} "
                + $"{kind.Count(a => a.Opinion is { Fits: true, Wrong.Count: > 0 }),26}");
        }

        // The design's bar. A colour is another matter: such a caption is about its picture.
        var good = answers.Where(a => a.Question.Kind == Kind.Own).ToList();
        var swapped = answers.Where(a => a.Question.Kind is Kind.Neighbour or Kind.Further).ToList();
        Share(swapped).Should().BeGreaterThanOrEqualTo(.8, "it has to confirm 8 of 10 wrong captions");
        Share(good).Should().BeLessThanOrEqualTo(.05, "it may reject 1 in 20 good ones");

        static double Share(List<(Question, CaptionOpinion? Opinion)> of) => (double)of.Count(a => a.Opinion is { Fits: false }) / of.Count;
    }

    // Spread evenly over all sets, always the same ones, and mixed, so that a model that slows down or tires does so for all kinds.
    private static List<Question> Questions(string root)
    {
        var reader = new DatasetReader();
        List<Question> all = [];
        foreach (var name in Directory.GetDirectories(root).Order(StringComparer.OrdinalIgnoreCase).Select(Path.GetFileName))
        {
            var items = reader.ReadContent(reader.Read(root, name!)!.Versions.MaxBy(v => v.Number)!).Items.Where(i => !i.Media.IsVideo && !string.IsNullOrWhiteSpace(i.Caption)).ToList();
            var trigger = CaptionRules.ProposedTrigger(items.Select(i => i.Caption)) ?? "";
            for (var i = 0; i < items.Count; i++)
            {
                var (media, own) = (items[i].Media, items[i].Caption);
                all.Add(new Question(Kind.Own, media, own, trigger));
                foreach (var (kind, step) in new[] { (Kind.Neighbour, 1), (Kind.Further, Math.Max(2, items.Count / 2)) })
                {
                    var other = items[(i + step) % items.Count].Caption;
                    if (other != own) all.Add(new Question(kind, media, other, trigger));
                }

                if (Recoloured(own) is { } changed) all.Add(new Question(Kind.Colour, media, changed, trigger));
            }
        }

        return [.. all.GroupBy(q => q.Kind).SelectMany(Some).OrderBy(q => q.At).Select(q => q.Question)];

        static IEnumerable<(double At, Question Question)> Some(IEnumerable<Question> of)
        {
            var list = of.ToList();
            var count = Math.Min(Most, list.Count);
            for (var i = 0; i < count; i++) yield return ((double)i / count, list[i * list.Count / count]);
        }
    }

    private static string? Recoloured(string caption)
    {
        var match = Regex.Match(caption, @"\b(black|white|red|blue|green|yellow|pink|purple)(?=\s+(hair|eyes|dress|shirt|skirt|jacket|gloves)\b)", RegexOptions.IgnoreCase);
        if (!match.Success) return null;

        var another = match.Value.ToLowerInvariant() switch { "green" or "blue" => "red", "yellow" => "blue", _ => "green" };
        return caption[..match.Index] + another + caption[(match.Index + match.Length)..];
    }

    private sealed class TrialFactAttribute : FactAttribute
    {
        public TrialFactAttribute()
        {
            if (new[] { Engine, Sets }.Any(v => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v)))) Skip = $"Starts a real engine: set {Engine} and {Sets}.";
        }
    }
}
