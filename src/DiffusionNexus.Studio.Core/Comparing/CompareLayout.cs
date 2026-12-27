namespace DiffusionNexus.Studio.Core.Comparing;

/// <summary>How the two pictures stand to each other (#113).</summary>
public enum CompareLayout
{
    /// <summary>One over the other: Before left of the line, After right of it.</summary>
    Slider,

    /// <summary>Beside each other, both at the same place and zoom.</summary>
    SideBySide
}

/// <summary>What the bar of pictures below the two does. Always the user's choice.</summary>
public enum CompareBar
{
    Shown,

    /// <summary>It is away, and slides up while the mouse is at the lower edge.</summary>
    AutoHide,

    Hidden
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
