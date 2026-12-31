namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>Makes a PNG of a picture that trainers do not read. Core reads no pictures itself.</summary>
public interface IPngMaker
{
    /// <summary>
    /// Writes the picture as an opaque PNG, of a moving one its first picture; what is transparent becomes white. Throws <see cref="InvalidDataException"/> when the file is
    /// no picture, and the original I/O error when it cannot be read.
    /// </summary>
    void Make(string picture, Stream png);
}
