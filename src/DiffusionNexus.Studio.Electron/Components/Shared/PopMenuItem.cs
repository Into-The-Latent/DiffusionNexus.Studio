namespace DiffusionNexus.Studio.Electron.Components.Shared;

/// <param name="Danger">It deletes something.</param>
public sealed record PopMenuItem(string Label, Func<Task> Run, bool Danger = false);
