namespace DiffusionNexus.Studio.Electron.Components.Comparing;

/// <summary>A picture on the <see cref="CompareStage"/>.</summary>
/// <param name="Url">Another file has another address: the stage tells pictures apart by it.</param>
/// <param name="Place">Where it is from: "Portraits V2".</param>
/// <param name="Size">Null while it is not known.</param>
public sealed record StagePicture(string Url, string Name, string Place, (int Width, int Height)? Size)
{
    /// <summary>
    /// The proportions of the two differ by more than 1 %: a crop, or an extended picture. Less is rounding, and the script draws both over the same frame then
    /// (shell.js, the same limit). False while a size is not known.
    /// </summary>
    internal static bool HaveDifferentProportions(StagePicture? a, StagePicture? b)
    {
        if (a?.Size is not { } one || b?.Size is not { } other || one.Height == 0 || other.Width == 0) return false;

        return Math.Abs((double)one.Width * other.Height / ((double)one.Height * other.Width) - 1) > 0.01;
    }
}
