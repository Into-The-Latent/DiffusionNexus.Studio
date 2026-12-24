namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// The tags the Gallery is filtered by (#83), by name and in the order they were ticked. Never changed: another choice is another value. Two
/// are equal when they hold the same names in the same order, which is the order the page shows them in.
/// </summary>
public sealed class GalleryTagChoice : IEquatable<GalleryTagChoice>
{
    private const char Between = '\n';

    private readonly string[] _names;

    private GalleryTagChoice(string[] names) => _names = names;

    public static GalleryTagChoice None { get; } = new([]);

    public IReadOnlyList<string> Names => _names;

    public int Count => _names.Length;

    /// <summary>The tag is ticked. Its very name: the tagger's words are told apart by case.</summary>
    public bool Contains(string name) => _names.Contains(name, StringComparer.Ordinal);

    /// <summary>The same with this tag ticked last; unchanged when it is ticked already.</summary>
    public GalleryTagChoice With(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Contains(name) ? this : new GalleryTagChoice([.. _names, name]);
    }

    /// <summary>The same without these tags; unchanged when none of them is ticked.</summary>
    public GalleryTagChoice Without(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        string[] left = [.. _names.Except(names, StringComparer.Ordinal)];
        return left.Length == _names.Length ? this : left.Length == 0 ? None : new GalleryTagChoice(left);
    }

    /// <summary>What tells two filters apart: the same tags hide the same files, in whatever order they were ticked. Not for the screen.</summary>
    public string Identity => string.Join(Between, _names.Order(StringComparer.Ordinal));

    public bool Equals(GalleryTagChoice? other) => other is not null && _names.AsSpan().SequenceEqual(other._names);

    public override bool Equals(object? obj) => Equals(obj as GalleryTagChoice);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var name in _names) hash.Add(name, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}
