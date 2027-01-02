using DiffusionNexus.Studio.Core.Installations;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <summary>A program Studio can install (#190).</summary>
/// <param name="Id">The catalog's entry for it.</param>
/// <param name="Short">What sets it apart from the others, in a few words.</param>
/// <param name="About">What it is for, in a sentence or two.</param>
/// <param name="Bytes">About what it takes on the disk when it is installed.</param>
public sealed record InstallableProgram(Guid Id, InstallationKind Kind, string Name, string Short, string About, long Bytes);

/// <summary>What installing a program would mean on this PC.</summary>
/// <param name="Folder">The installation's own: new or empty, and everything of it is in there.</param>
/// <param name="GoesTo">Where in it the program itself is.</param>
/// <param name="FreeBytes">On the folder's drive; null: Windows does not say.</param>
/// <param name="AlsoInstalls">What is missing for all of Windows and gets installed too. Windows may ask for permission then.</param>
/// <param name="CardWarning">What the graphics card means for it, in a sentence; null: it fits.</param>
/// <param name="AsksForProcessor">Without a card that fits, this one can be installed for the processor alone; the user has to say so.</param>
/// <param name="Problem">Why it cannot be installed there, in a sentence; null: it can.</param>
public sealed record ProgramOffer(
    InstallableProgram Program, string Folder, string GoesTo, long? FreeBytes, IReadOnlyList<string> AlsoInstalls, string? CardWarning, bool AsksForProcessor, string? Problem);

/// <summary>What Studio can install. Asking changes nothing on this PC.</summary>
public interface IProgramCatalog
{
    /// <summary>The ones Studio brings along; none when its catalog cannot be read, and the log says why. Never throws for what it finds.</summary>
    Task<IReadOnlyList<InstallableProgram>> ListAsync(CancellationToken ct = default);

    /// <param name="folder">As the user chose it; null: Studio's own proposal.</param>
    /// <param name="beside">The folders of the programs that are here already, or will be, the newest first: a new one is proposed beside them, and never in one of them, also when it is not there yet.</param>
    /// <returns>Null: there is no such program.</returns>
    Task<ProgramOffer?> OfferAsync(Guid id, string? folder, IReadOnlyList<string> beside, CancellationToken ct = default);
}
