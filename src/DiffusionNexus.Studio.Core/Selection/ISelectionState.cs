namespace DiffusionNexus.Studio.Core.Selection;

/// <summary>
/// What the selection bar's frame needs, without the item type: the bar reads the model itself, so
/// its numbers can never go stale or differ from the grid's ("Select all N" is the grid's list).
/// </summary>
public interface ISelectionState
{
    int Count { get; }

    /// <summary>How many items are visible: what Select all takes.</summary>
    int Total { get; }

    event Action? Changed;

    void SelectAll();

    void Clear();
}
