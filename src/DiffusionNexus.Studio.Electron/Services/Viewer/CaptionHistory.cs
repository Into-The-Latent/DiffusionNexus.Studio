namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>A caption and the way back to what it was. Line ends are <c>\n</c>, as in a text box.</summary>
public sealed class CaptionHistory(string text)
{
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();

    public string Text { get; private set; } = text;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>The user is done with a change. False when the text is the same as before.</summary>
    public bool Commit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text == Text) return false;

        _undo.Push(Text);
        _redo.Clear();
        Text = text;
        return true;
    }

    public void Undo()
    {
        if (!_undo.TryPop(out var before)) return;

        _redo.Push(Text);
        Text = before;
    }

    public void Redo()
    {
        if (!_redo.TryPop(out var after)) return;

        _undo.Push(Text);
        Text = after;
    }

    /// <summary>Puts a text one Undo step back, behind the one that shows: what somebody else wrote and the save replaced.</summary>
    public void PutBehind(string other) => _undo.Push(other);
}

/// <summary>What became of the last change of a caption, when it is not simply saved.</summary>
/// <param name="Failed">The text is only on the screen: it can be saved again.</param>
public sealed record CaptionNote(string Text, bool Failed);

public enum CaptionMarkKind
{
    /// <summary>Its turn comes later. The user may still type a caption: then theirs stays.</summary>
    Waiting,

    /// <summary>Right now: nobody types in its box.</summary>
    Writing,

    /// <summary>The text in the box is the engine's, and on the disk.</summary>
    New,

    /// <summary>The user was faster.</summary>
    Skipped,
    Failed
}

/// <summary>What the engine does with a caption, or did in its last run (#117).</summary>
public sealed record CaptionMark(CaptionMarkKind Kind, string Text);
