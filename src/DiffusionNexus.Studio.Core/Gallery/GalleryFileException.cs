namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// Something in a gallery folder could not be read or written. The message is a whole sentence for the page. What it speaks of was
/// not changed.
/// </summary>
public sealed class GalleryFileException(string message, Exception? inner = null) : Exception(message, inner);
