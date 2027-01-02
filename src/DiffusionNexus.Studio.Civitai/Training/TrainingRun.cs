namespace DiffusionNexus.Studio.Civitai.Training;

/// <summary>Civitai's three kinds of Buzz. A training is paid with the one that is named, and with no other.</summary>
public enum BuzzKind
{
    /// <summary>Earned on Civitai; cannot be bought.</summary>
    Blue,

    /// <summary>Bought by card; not for mature pictures.</summary>
    Green,

    /// <summary>Bought with crypto.</summary>
    Yellow
}

/// <summary>
/// A training, as far as its price goes. <b>It holds numbers and a row of the table, never a text:</b> so nothing of the user's (a name, a trigger
/// word, a prompt, a caption, a file) can get into a price request.
/// </summary>
/// <param name="Steps">How long it learns.</param>
/// <param name="Saved">How many LoRAs are saved on the way.</param>
/// <param name="Pictures">How many pictures the set has.</param>
/// <param name="Prompts">How many test prompts there are.</param>
public sealed record TrainingRun(TrainingBase Base, int Steps, int Saved, double LearningRate, int Dim, int Batch, int Pictures, int Prompts)
{
    public const int MostSteps = 10_000, MostSaved = 20, MostDim = 256, MostPictures = 1000;

    /// <summary>Civitai refuses a longer one, in characters.</summary>
    public const int MostCaption = 8192;

    /// <summary>With the base model's own numbers.</summary>
    public static TrainingRun Of(TrainingBase of, int steps, int pictures, int prompts) =>
        new(of, steps, of.Saved, of.LearningRate, of.Dim, of.Batch, pictures, prompts);

    /// <summary>In the same share to the size as the base model's own.</summary>
    public int Alpha => Math.Max(1, (int)Math.Round((double)Dim * Base.Alpha / Base.Dim));
}
