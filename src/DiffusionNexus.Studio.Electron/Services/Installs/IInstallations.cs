using DiffusionNexus.Studio.Core.Installations;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

public enum ProgramState
{
    Off,

    /// <summary>It runs, and its page does not answer yet.</summary>
    Starting,
    Running,

    /// <summary>"Stop" was clicked.</summary>
    Stopping,

    /// <summary>It runs, and not because of Studio: Studio neither starts nor stops it.</summary>
    Elsewhere
}

/// <summary>One installation and how it stands. Never changed, only replaced.</summary>
/// <param name="Address">Its page, once that has answered.</param>
/// <param name="Said">Why it did not start, or that it has ended by itself.</param>
/// <param name="WhyNoStart">What is in the way of a start.</param>
/// <param name="HasOutput">It was started before, and what it wrote is there.</param>
/// <param name="IsMissing">Its folder is not there right now.</param>
/// <param name="Version">What its git says; null: nobody can tell, or nobody has looked yet.</param>
public sealed record InstallationRow(Installation Installation, ProgramState State, string? Address = null, string? Said = null, string? WhyNoStart = null, bool HasOutput = false, bool IsMissing = false, string? Version = null)
{
    public bool CanStart => State == ProgramState.Off && WhyNoStart is null;
}

/// <summary>What a look at an installation's folder says.</summary>
public sealed record FolderFacts(bool IsThere, string? Version);

/// <param name="IsKnown">False: nobody has looked yet.</param>
/// <param name="Problem">Why the list could not be read; the rows are as they were known before.</param>
public sealed record InstallationsState(IReadOnlyList<InstallationRow> Rows, bool IsKnown, string? Problem = null)
{
    public static InstallationsState Empty { get; } = new([], false);
}

/// <summary>
/// The AI programs on this PC that the user has registered (#166), one list for the app. Making it asks nobody. What the user asked for is done also when the page was left. Whatever cannot be saved
/// is an <see cref="InstallationException"/> with a sentence for the page; how a start or a stop went is in the row.
/// </summary>
public interface IInstallations
{
    InstallationsState Current { get; }

    /// <summary>Raised on any thread.</summary>
    event Action? Changed;

    /// <summary>The AI-Toolkit "Train with AI-Toolkit…" uses: the marked one, else the first. Null: there is none, or nobody has looked yet.</summary>
    InstallationRow? ForTraining { get; }

    /// <summary>Reads the list and asks how each of them stands.</summary>
    Task LookAsync();

    /// <param name="draft">Its id is not used.</param>
    /// <param name="showPictures">The folder it puts its pictures in becomes a gallery folder.</param>
    /// <returns>The new one's id.</returns>
    Task<string> AddAsync(Installation draft, bool showPictures = false);

    Task ChangeAsync(string id, string name, InstallationKind kind, string? script);

    Task UseForTrainingAsync(string id);

    /// <summary>Takes it off the list. No file of it is touched.</summary>
    Task RemoveAsync(string id);

    Task StartAsync(string id);

    /// <summary>Ends what Studio has started, and nothing else.</summary>
    Task StopAsync(string id);

    /// <summary>Ends it and starts it again. When it cannot be ended, nothing is started.</summary>
    Task RestartAsync(string id);

    /// <summary>Whether this AI-Toolkit, which runs, has a training on the graphics card; null: it does not say. One this Studio has started and whose page was never there has none.</summary>
    Task<bool?> TrainsAsync(string id);

    /// <summary>The last lines it wrote since it was started, without the keys Studio knows. Null: there is nothing.</summary>
    Task<RunLogEnd?> ReadOutputAsync(string id);

    /// <summary>The file with all of it; null: there is none.</summary>
    string? OutputFileOf(string id);
}
