namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// Studio's library is not open (still opening, or it could not be opened): the message is the sentence for the page (review
/// round 3 of #46). An <see cref="InvalidOperationException"/>, so every existing <c>catch</c> of that type keeps working;
/// a caller that shows an exception's text as the library's own sentence shows it of this type only, never of any other
/// <see cref="InvalidOperationException"/> (a disposed context's "Cannot access a disposed object…").
/// </summary>
public sealed class LibraryNotOpenException(string message) : InvalidOperationException(message);
