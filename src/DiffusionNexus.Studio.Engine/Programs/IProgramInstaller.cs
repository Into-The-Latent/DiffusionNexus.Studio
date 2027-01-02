using DiffusionNexus.Studio.Core.Files;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <summary>What is to be installed, as the user confirmed it.</summary>
/// <param name="Name">What the user calls it. It is a detail in the log and never in a message.</param>
/// <param name="Folder">The installation's own (<see cref="ProgramOffer.Folder"/>).</param>
public sealed record ProgramOrder(Guid ProgramId, string Name, string Folder, bool IsForProcessor);

/// <param name="Words">What is being done, in fixed words: they are shown in both content modes.</param>
/// <param name="Number">From 1 on.</param>
public sealed record ProgramStep(string Words, int Number, int Of);

public enum ProgramOutcome
{
    Done,

    /// <summary>The user stopped it.</summary>
    Stopped,
    Failed,

    /// <summary>Studio was closed: nothing says that it has ended.</summary>
    Cut
}

/// <param name="Reason">Why it failed, in a sentence that names nothing of the user's.</param>
/// <param name="Missing">What did not work and did not stop it: the program can be started without it.</param>
public sealed record ProgramEnd(ProgramOutcome Outcome, string? Reason, IReadOnlyList<string> Missing);

/// <summary>Who hears how it goes. Called from any thread.</summary>
public sealed record ProgramReports
{
    /// <summary>Another installation is under way, of this name. Until the first <see cref="Step"/>.</summary>
    public Action<string> WaitsFor { get; init; } = _ => { };

    /// <summary>The folder is there, still empty: this is what Windows knows it by. Whoever throws here ends the installation before it has begun.</summary>
    public Action<FileIdentity?> Made { get; init; } = _ => { };

    public Action<ProgramStep> Step { get; init; } = _ => { };

    /// <summary>What the installation and its programs print. It may hold anything.</summary>
    public Action<string> Line { get; init; } = _ => { };

    /// <summary>Asked after a stop.</summary>
    public Func<bool> IsAppEnding { get; init; } = () => false;
}

/// <summary>What an installation that never came to its end has left.</summary>
/// <param name="NewerFiles">How many files came into it, or were changed, after its end: somebody has used it all the same.</param>
/// <param name="NewerNames">Some of them, from the folder on.</param>
/// <param name="IsComplete">It can be started, and nobody has noted how its installation ended: it may have worked.</param>
/// <param name="Unknown">Why nobody can tell right now what is there; the rest says nothing then, and nothing may be forgotten or begun anew.</param>
public sealed record ProgramLeftover(string Folder, long Bytes, int NewerFiles, IReadOnlyList<string> NewerNames, bool IsComplete = false, string? Unknown = null);

/// <summary>Installs the programs of <see cref="IProgramCatalog"/>, one after the other, and takes away what one left that did not work (#190).</summary>
public interface IProgramInstaller
{
    /// <summary>Runs to its end. Never throws: whatever goes wrong is the answer.</summary>
    Task<ProgramEnd> RunAsync(ProgramOrder order, ProgramReports reports, CancellationToken ct);

    /// <summary>What is there of an installation that never came to its end; null: nothing of it. Never throws but for <paramref name="ct"/>.</summary>
    /// <param name="identity">As <see cref="ProgramReports.Made"/> told it. Another folder at that place is somebody else's.</param>
    /// <param name="end">When it ended.</param>
    Task<ProgramLeftover?> LookAsync(string folder, FileIdentity identity, DateTimeOffset end, CancellationToken ct = default);

    /// <summary>Deletes it for good. Only for an installation that never came to its end.</summary>
    /// <param name="line">Told the details of what went wrong. It may hold any name.</param>
    /// <returns>Null: there is nothing of it any more. Otherwise why not, in a sentence.</returns>
    Task<string?> RemoveAsync(string folder, FileIdentity identity, Action<string>? line = null);
}
