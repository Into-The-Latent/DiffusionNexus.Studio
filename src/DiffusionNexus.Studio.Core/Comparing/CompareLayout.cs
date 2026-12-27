namespace DiffusionNexus.Studio.Core.Comparing;

/// <summary>How the two pictures stand to each other (#113).</summary>
public enum CompareLayout
{
    /// <summary>One over the other: Before left of the line, After right of it.</summary>
    Slider,

    /// <summary>Beside each other, both at the same place and zoom.</summary>
    SideBySide
}

/// <summary>How large the pictures are before anybody zooms.</summary>
public enum CompareFit
{
    /// <summary>The whole picture.</summary>
    Fit,

    /// <summary>No empty space: edges are cut off.</summary>
    Fill,

    /// <summary>One pixel of the larger picture is one pixel of the screen.</summary>
    One
}
