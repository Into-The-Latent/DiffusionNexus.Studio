namespace DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

/// <summary>What the painted import surface says. The page decides the state; the surface only draws it.</summary>
public enum ImportSurfaceState
{
    /// <summary>The probe has not answered yet.</summary>
    Checking,

    /// <summary>The old library can be imported: a click starts the import.</summary>
    Found,

    /// <summary>No file at the path: the way out is Settings.</summary>
    NotFound,

    /// <summary>The old app has not updated its database yet: a click checks again.</summary>
    TooOld,

    /// <summary>The file could not be read: a click checks again, Settings picks another file.</summary>
    Unreadable,

    /// <summary>An import runs: only Cancel.</summary>
    Importing,

    /// <summary>The last run failed with no card saved: a click starts it again.</summary>
    Failed,

    /// <summary>
    /// The last import run completed, yet no LoRA file of it is on this PC (its drive not connected, say). Nothing to
    /// click: the missing-files note is the way on, and importing again lives in Settings.
    /// </summary>
    ImportedNothing,

    /// <summary>Studio's own library cannot be used: nothing to click.</summary>
    Unavailable,
}
