using System.Globalization;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <param name="VersionFolder">Where it is noted.</param>
/// <param name="Picture">One of the step's test pictures, for its card; null: none.</param>
/// <param name="Name">Of the LoRA. Its file has the step behind it.</param>
/// <param name="Trigger">Empty: none.</param>
/// <param name="BaseModel">In Civitai's words.</param>
/// <param name="LoraFolder">One of the user's.</param>
/// <param name="IsNsfw">The version is.</param>
public sealed record HomeOrder(
    string VersionFolder, StartedTraining Training, SavedStep Step, string? Picture, string Name, string Trigger, string BaseModel, string LoraFolder, bool ByBaseModel, bool IsNsfw)
{
    public string FileName => FileNameOf(Name, Step.Step);

    public static string FileNameOf(string name, int? step) => step is { } number ? string.Create(CultureInfo.InvariantCulture, $"{name}_{number}") : name;

    // The library knows a file by its path, in one spelling.
    public string Folder => Path.GetFullPath(LoraFolderRule.TargetDirectory(LoraFolder, BaseModel, category: null, ByBaseModel, byCategory: false));
}

/// <param name="File">Where the LoRA is now, which may be another name than the one that was asked for; null: it was not added, and nothing is left of it.</param>
/// <param name="Problem">What went wrong, as a sentence.</param>
public sealed record HomeOutcome(string? File, string? Problem);

/// <summary>Brings a saved step of a training into a LoRA folder and into Studio's library. One after the other in the whole app: the same step twice at once is then the same file.</summary>
public sealed class TrainedLoras(ILoraLibrary library, IStudioDatabase database, TimeProvider clock, ILogger<TrainedLoras>? logger = null)
{
    private readonly ILogger _log = logger ?? NullLogger<TrainedLoras>.Instance;
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Throws nothing but the caller's cancel, which counts until the files are copied.</summary>
    public async Task<HomeOutcome> AddAsync(HomeOrder order, IProgress<FileProgress>? progress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        await _one.WaitAsync(ct);
        var step = _log.Step("Adding a trained LoRA to the library", order.Name, clock);
        try
        {
            // Asked first: nothing is copied that no row would name.
            var status = database.Status;
            if (status.IsOpening()) return Not("Studio's library is still opening. Try again in a moment.");
            if (status != DatabaseStatus.Ready) return Not("Studio's library could not be opened, so it cannot take the LoRA.");

            // Off the page's thread: gigabytes are hashed, and the library may wait for its lock.
            var (picture, isNsfw, pictureProblem) = ((OwnLoraPicture?)null, order.IsNsfw, (string?)null);
            var copy = await Task.Run(async () =>
            {
                // One nobody can read is not put beside the LoRA.
                (var asked, pictureProblem) = PictureOf(order.Picture);
                var made = await LoraCopy.MakeAsync(order.Step, asked?.Path, order.Folder, order.FileName, clock.GetUtcNow().UtcDateTime, progress, ct);
                (picture, var problem) = PictureOf(made.Picture);
                pictureProblem ??= made.PictureProblem ?? problem;

                // The copy takes a while, and it may have been marked meanwhile. Only ever more: what was shown at the click counts too.
                isNsfw |= DatasetSettingsFile.IsMarkedNsfw(order.VersionFolder);
                return made;
            }, ct);
            try
            {
                var lora = new OwnLora(order.Name, VersionName(order.Step.Step), order.BaseModel, order.Trigger.Length > 0 ? [order.Trigger] : [], copy.Files, picture, isNsfw);
                await Task.Run(() => library.AddOwnAsync(lora, CancellationToken.None), CancellationToken.None);
            }
            catch (Exception ex)
            {
                await Task.Run(copy.TakeBack, CancellationToken.None);
                step.Failed(ex, order.Name);
                return new HomeOutcome(null, "Studio's library could not take the LoRA, so it was not added. The Console says why.");
            }

            var file = copy.Files[0].Path;
            step.Done(detail: file);
            if (pictureProblem is not null) _log.Warning("The picture of a trained LoRA could not be taken", $"{order.Picture}: {pictureProblem}");
            string?[] problems = [pictureProblem is null ? null : "The LoRA was added without its picture. The Console says why.", await NoteAsync(order, file)];
            return new HomeOutcome(file, problems.Any(p => p is not null) ? string.Join(" ", problems.OfType<string>()) : null);
        }
        catch (DatasetFileException ex)
        {
            step.Failed(ex.InnerException, $"{order.Name}: {ex.Message}");
            return new HomeOutcome(null, ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            step.Stopped(detail: order.Name);
            throw;
        }
        finally
        {
            _one.Release();
        }

        HomeOutcome Not(string why)
        {
            step.Failed(detail: $"{order.Name}: {why}");
            return new HomeOutcome(null, why);
        }
    }

    /// <summary>What the step is called, in the library and on the page.</summary>
    public static string VersionName(int? step) => step is { } number ? $"Step {LibraryText.Number(number)}" : "Last step";

    // From here on the LoRA is the user's: nothing is taken back.
    private async Task<string?> NoteAsync(HomeOrder order, string file)
    {
        try
        {
            await Task.Run(() => TrainingFile.NoteAdded(order.VersionFolder, order.Training.Id, new AddedLora(order.Step.Step, file)), CancellationToken.None);
            return null;
        }
        catch (DatasetFileException ex)
        {
            _log.Warning("A trained LoRA could not be noted in its dataset", $"{file}: {ex.Message}", ex.InnerException);
            return $"The LoRA was added, but its dataset does not know it: {ex.Message}";
        }
    }

    // One nobody can read is no picture.
    private static (OwnLoraPicture? Picture, string? Problem) PictureOf(string? path)
    {
        if (path is null) return (null, null);

        try
        {
            using var stream = File.OpenRead(path);
            using var codec = SKCodec.Create(stream);
            return codec is null ? (null, "This is no picture.") : (new OwnLoraPicture(path, codec.Info.Width, codec.Info.Height), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, ex.Message);
        }
    }
}
