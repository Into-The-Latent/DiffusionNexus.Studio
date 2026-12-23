namespace DiffusionNexus.Studio.Electron.Components.Grid;

/// <summary>How a <c>SelectableGrid</c> lays out its tiles. The selection does not depend on it.</summary>
public enum GridLayout
{
    /// <summary>Square cells; pictures are cropped to fill them.</summary>
    Grid,

    /// <summary>Rows of equal height (180 px); each tile as wide as its picture's proportions need, never cropped.</summary>
    Showcase,

    /// <summary>
    /// Columns of one width, each picture in its own proportions, a landscape one two columns wide (#84, <see cref="MasonryLayout"/>). Only a
    /// windowed grid draws it, because the width of the grid comes from the script; any other draws <see cref="Grid"/>.
    /// </summary>
    Masonry
}
