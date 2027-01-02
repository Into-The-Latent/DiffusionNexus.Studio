using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Engine.Programs;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

public enum ProgramState
{
    Off,

    /// <summary>It runs, and its page does not answer yet.</summary>
    Starting,
    Running,

    /// <summary>"Stop" was clicked.</summary>
    Stopping,

    /// <summary>It is being brought up to date, and cannot be started meanwhile.</summary>
    Updating,

    /// <summary>It runs, and not because of Studio: Studio neither starts nor stops it.</summary>
    Elsewhere,

    /// <summary>It will be installed when another one is.</summary>
    Waiting,
    Installing,

    /// <summary>Studio looks at what an installation that did not work has left, before it is taken away or begun anew.</summary>
    Checking,

    /// <summary>What it has left is taken away.</summary>
    Removing,

    /// <summary>Its installation never came to its end.</summary>
    NotInstalled
}

/// <summary>What the user wants to have installed.</summary>
/// <param name="ProgramId">As <see cref="IProgramCatalog"/> has it.</param>
/// <param name="Folder">The installation's own (<see cref="ProgramOffer.Folder"/>).</param>
public sealed record InstallDraft(Guid ProgramId, InstallationKind Kind, string Name, string Folder, bool IsForProcessor = false, bool IsForTraining = false);

/// <summary>How an installation goes that is not finished.</summary>
/// <param name="Seconds">Since its own work began; null: it has not, or another Studio does it.</param>
/// <param name="Step">What it is at, in fixed words.</param>
/// <param name="Number">0: nobody knows yet.</param>
/// <param name="WaitsFor">The name of the one before it.</param>
/// <param name="IsDone">It is installed, and only the list could not be saved: there is nothing to take away.</param>
/// <param name="HasFolder">Its folder was made.</param>
public sealed record InstallProgress(int? Seconds, string? Step, int Number, int Of, string? WaitsFor, bool IsDone = false, bool HasFolder = false);

/// <summary>How a start goes.</summary>
/// <param name="Seconds">Since it was started; null: an earlier Studio did that.</param>
/// <param name="Bytes">How much it has written.</param>
/// <param name="QuietSeconds">How long it has written nothing new.</param>
/// <param name="LastLine">The last one it wrote, without the keys Studio knows. It may name anything: not for SFW mode.</param>
public sealed record StartProgress(int? Seconds, long Bytes, int QuietSeconds, string? LastLine);

/// <summary>How an update goes.</summary>
/// <param name="Seconds">Since it began; null: an earlier Studio did that.</param>
/// <param name="Step">What it is at, in fixed words.</param>
public sealed record UpdateProgress(int? Seconds, string? Step);

/// <summary>What a program has written since it was started.</summary>
/// <param name="QuietSeconds">How long there has been nothing new.</param>
public sealed record ProgramText(RunLogEnd End, long Bytes, int QuietSeconds);

/// <summary>One installation and how it stands. Never changed, only replaced.</summary>
/// <param name="Address">Its page, once that has answered.</param>
/// <param name="Said">Why it did not start, or that it has ended by itself.</param>
/// <param name="WhyNoStart">What is in the way of a start.</param>
/// <param name="HasOutput">It was started before, and what it wrote is there.</param>
/// <param name="IsMissing">Its folder is not there right now.</param>
/// <param name="Start">Only while it starts.</param>
/// <param name="HasFailed">The last start or update came to nothing.</param>
/// <param name="Update">What is new for it; null: nothing, or nobody knows.</param>
/// <param name="Updating">Only while it is updated.</param>
/// <param name="Version">What its git says; null: nobody can tell, or nobody has looked yet.</param>
/// <param name="Installing">It is not installed yet, or its installation did not work: it can neither be started nor used.</param>
/// <param name="IsNew">Studio has just installed it, and it was not started since.</param>
public sealed record InstallationRow(Installation Installation, ProgramState State, string? Address = null, string? Said = null, string? WhyNoStart = null, bool HasOutput = false, bool IsMissing = false, string? Version = null,
    StartProgress? Start = null, bool HasFailed = false, UpdateFinding? Update = null, UpdateProgress? Updating = null,
    InstallProgress? Installing = null, bool IsNew = false)
{
    public bool IsInstalled => Installing is null;

    /// <summary>Studio works on it or runs it, and can end that. What another Studio installs is that one's.</summary>
    public bool CanStop => State is ProgramState.Starting or ProgramState.Running or ProgramState.Updating or ProgramState.Waiting || State == ProgramState.Installing && Said is null;

    public bool CanStart => State == ProgramState.Off && WhyNoStart is null;

    public bool CanUpdate => State == ProgramState.Off && !IsMissing && InstallationUpdater.Knows(Installation.Kind);
}

/// <summary>What a look at an installation's folder says.</summary>
/// <param name="IsUnfinished">Its last update has not come to its end.</param>
public sealed record FolderFacts(bool IsThere, string? Version, bool IsUnfinished = false);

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

    /// <summary>Ends what Studio has started, and nothing else. An update is ended between two of its steps, or in one that can be repeated.</summary>
    Task StopAsync(string id);

    /// <summary>Ends it and starts it again. When it cannot be ended, nothing is started.</summary>
    Task RestartAsync(string id);

    /// <summary>Asks for all of them what is new, each at most every ten minutes. None of their files is touched, and what does not answer is no fault.</summary>
    Task LookForUpdatesAsync();

    /// <summary>Asks now, and the row says what came of it.</summary>
    Task CheckForUpdatesAsync(string id);

    /// <summary>Brings it up to date, unless it runs. The row says how it goes and what came of it.</summary>
    /// <param name="agreed">The question of its <see cref="UpdateFinding"/>, when the user has said yes to it.</param>
    Task UpdateAsync(string id, string? agreed = null);

    /// <summary>Whether this AI-Toolkit, which runs, has a training on the graphics card; null: it does not say. One this Studio has started and whose page was never there has none.</summary>
    Task<bool?> TrainsAsync(string id);

    /// <summary>The last lines it wrote since it was started, without the keys Studio knows. Null: there is nothing.</summary>
    Task<ProgramText?> ReadOutputAsync(string id);

    /// <summary>The file with all of it; null: there is none.</summary>
    string? OutputFileOf(string id);

    /// <summary>Installs a program. It is in the list at once, and its row says how it goes and what came of it; <see cref="StopAsync"/> ends it.</summary>
    /// <returns>The new one's id, also once it is installed.</returns>
    Task<string> InstallAsync(InstallDraft draft);

    /// <summary>What an installation that did not work has left. Null: nothing.</summary>
    Task<ProgramLeftover?> LookAtLeftoverAsync(string id);

    /// <summary>Takes away what it has left and begins anew.</summary>
    /// <param name="agreed">What the user was shown and has said yes to: there are files in it which may be theirs, or it may be complete.</param>
    /// <returns>It is so, or there is more by now than was agreed to, and nothing was done: the user has to be asked. Null: it goes on.</returns>
    Task<ProgramLeftover?> TryAgainAsync(string id, ProgramLeftover? agreed = null);

    /// <summary>Deletes for good what an installation that did not work has left, and takes it off the list. The row says why when it cannot.</summary>
    /// <param name="agreed">What the user was shown and has said yes to; null: that there is nothing.</param>
    /// <returns>There is more by now than was agreed to, and nothing was done: the user has to be asked. Null: it is done.</returns>
    Task<ProgramLeftover?> RemoveLeftoverAsync(string id, ProgramLeftover? agreed);

    /// <summary>Takes one that did not work off the list and leaves its folder as it is: the user may have got it to work.</summary>
    Task KeepLeftoverAsync(string id);

    /// <summary>Studio is closing: what is being installed ends, and can be tried again next time.</summary>
    Task EndInstallingAsync();
}
