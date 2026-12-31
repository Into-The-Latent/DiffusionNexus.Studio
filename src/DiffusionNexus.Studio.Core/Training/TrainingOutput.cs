using System.Globalization;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>A picture AI-Toolkit has made to show what a step can do.</summary>
/// <param name="Prompt">Which of the job's test prompts, from 0 on.</param>
public sealed record TestPicture(int Prompt, string Path);

/// <summary>What was saved at one step of a training.</summary>
/// <param name="Step">Null: the last file, which says no number.</param>
/// <param name="Files">One, or the two of a model that learns high and low noise apart: high first.</param>
/// <param name="Pictures">In the order of the prompts.</param>
public sealed record SavedStep(int? Step, IReadOnlyList<string> Files, IReadOnlyList<TestPicture> Pictures);

/// <summary>What AI-Toolkit has saved of a training, read from its folder: that works also when AI-Toolkit does not run, or has forgotten the job.</summary>
/// <param name="Steps">The last one at the end.</param>
/// <param name="Problem">Why it cannot be told, as a sentence. That is not the same as nothing.</param>
public sealed partial record TrainingOutput(IReadOnlyList<SavedStep> Steps, string? Problem)
{
    /// <summary>Reads and changes nothing. The names are those of AI-Toolkit's <c>BaseSDTrainProcess.save</c>.</summary>
    public static TrainingOutput Read(string folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);

        string[] files, samples;
        try
        {
            files = FilesIn(folder);
            samples = FilesIn(Path.Combine(folder, "samples"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new TrainingOutput([], $"The folder of the training cannot be read right now: {ex.Message}");
        }

        var pictures = PicturesOf(samples);
        var saved = new Regex($@"^{Regex.Escape(name)}(?:_LoRA)?(?:_(?<step>\d{{9}}))?(?:_(?<half>high|low)_noise)?\.safetensors$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var steps = files
            .Select(f => (Path: f, Match: saved.Match(Path.GetFileName(f))))
            .Where(f => f.Match.Success)
            .GroupBy(f => f.Match.Groups["step"] is { Success: true } step ? int.Parse(step.Value, CultureInfo.InvariantCulture) : (int?)null)
            .Select(g => (Step: g.Key, Files: Usable([.. g.Select(f => (f.Path, f.Match.Groups["half"].Value))])))
            .Where(s => s.Files.Count > 0)
            .OrderBy(s => s.Step ?? int.MaxValue)
            .ToList();

        // The last file is of the newest pictures' step, unless these belong to a step that was saved with its number.
        var newest = pictures.Count == 0 ? (int?)null : pictures.Keys.Max();
        if (steps.Any(s => s.Step >= newest)) newest = null;
        return new TrainingOutput([.. steps.Select(s => new SavedStep(s.Step, s.Files, (s.Step ?? newest) is { } step && pictures.TryGetValue(step, out var made) ? made : []))], null);
    }

    // Half a pair is of no use, and it is what there is while the other one is written.
    private static IReadOnlyList<string> Usable(List<(string Path, string Half)> files)
    {
        string? Of(string half) => files.Find(f => string.Equals(f.Half, half, StringComparison.OrdinalIgnoreCase)).Path;

        if (Of("") is { } whole) return [whole];
        return Of("high") is { } high && Of("low") is { } low ? [high, low] : [];
    }

    private static Dictionary<int, IReadOnlyList<TestPicture>> PicturesOf(IEnumerable<string> samples) => samples
        .Where(DatasetFiles.IsImage)
        .Select(f => (Path: f, Match: Sample().Match(Path.GetFileNameWithoutExtension(f))))
        .Where(f => f.Match.Success)
        .Select(f => (f.Path, Made: long.Parse(f.Match.Groups["made"].Value, CultureInfo.InvariantCulture), Step: int.Parse(f.Match.Groups["step"].Value, CultureInfo.InvariantCulture),
            Prompt: int.Parse(f.Match.Groups["prompt"].Value, CultureInfo.InvariantCulture)))
        .GroupBy(f => f.Step)
        .ToDictionary(g => g.Key, IReadOnlyList<TestPicture> (g) => [.. g.GroupBy(f => f.Prompt).OrderBy(p => p.Key).Select(p => new TestPicture(p.Key, p.MaxBy(f => f.Made).Path))]);

    // A folder that is not there holds nothing, but only when its drive is.
    private static string[] FilesIn(string folder)
    {
        try
        {
            return Directory.GetFiles(folder);
        }
        catch (DirectoryNotFoundException) when (Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root)
        {
            return Directory.Exists(root) ? [] : throw new IOException($"{root} is not there.");
        }
    }

    [GeneratedRegex(@"^(?<made>\d{1,18})__(?<step>\d{9})_(?<prompt>\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex Sample();
}
