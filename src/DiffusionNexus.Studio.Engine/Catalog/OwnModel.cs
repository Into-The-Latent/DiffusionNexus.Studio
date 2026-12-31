using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Engine.Catalog;

/// <summary>Two files the user has chosen for the engine, looked at (#144). Only its test caption shows whether it can write with them.</summary>
/// <param name="Files">Each in its place, whichever way round they were chosen, with the kind the file says; null: they cannot be used.</param>
/// <param name="Problem">Why not, in a sentence.</param>
public sealed record OwnModel(ModelFiles? Files, long Bytes, string? Problem)
{
    /// <summary>Both together take more memory than the graphics card has.</summary>
    public bool IsLargerThanTheCard { get; init; }

    internal static OwnModel Look(string model, string projector, ILogger log)
    {
        ArgumentException.ThrowIfNullOrEmpty(model);
        ArgumentException.ThrowIfNullOrEmpty(projector);

        var found = new GgufFile[2];
        string[] paths = [model, projector];
        for (var i = 0; i < paths.Length; i++)
        {
            var name = Path.GetFileName(paths[i]);
            try
            {
                found[i] = GgufFile.Read(paths[i]);
            }
            catch (InvalidDataException)
            {
                return No($"{name} is not a GGUF file, and the engine reads no others.");
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return No($"{name} is not there.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warning("A model file that was chosen for the engine could not be read.", paths[i], ex);
                return No($"{name} cannot be read right now. The Console says why.");
            }

            if (found[i].Architecture is null) return No($"{name} is damaged, or its download is not finished.");
        }

        if (FileIdentity.IsSameFile(model, projector)) return No("Both are the same file. The second one is the part that sees; its name mostly begins with \"mmproj\".");

        return (found[0].IsProjector, found[1].IsProjector) switch
        {
            (true, true) => No("Both files are the part that sees. The model itself is missing."),
            (false, false) => No("Neither file is the part that sees. It comes with the model, and its name mostly begins with \"mmproj\"."),
            (true, false) => Yes(projector, model, found[1]),
            _ => Yes(model, projector, found[0])
        };

        OwnModel No(string problem) => new(null, 0, problem);

        OwnModel Yes(string first, string second, GgufFile it) => new(new ModelFiles(first, second) { Handler = ModelKind.Of(it.Architecture) }, found[0].Bytes + found[1].Bytes, null);
    }
}
