# Install a Program Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans, inline. Steps use checkbox (`- [ ]`) syntax.

**Goal:** "+ New Installation" installs AI-Toolkit, ComfyUI, Forge, Automatic1111, Fooocus and ACE-Step from Studio (#190).

**Architecture:** The Engine project gets a second pair of doors on the Installer SDK beside the engine's: `IProgramCatalog` (what can be installed, what it means on this PC) and `IProgramInstaller` (one run, and taking away what a run left). `IInstallations` in the host owns the cards: one that is being installed is a row of its list, kept in a file of its own until it is finished.

**Tech Stack:** .NET 10, Installer SDK 2.9.0, Blazor Server, xUnit, bunit, FluentAssertions 7.

**Spec:** `docs/superpowers/specs/2027-01-02-install-from-studio-design.md`, issue #190. Branch `feature/install-from-studio`, PR 181 carries the design and this issue.

## Global Constraints

- Nothing real is installed by a test or by the builder: stand-ins only. The first installation of each program is the owner's.
- No new package. Build with 0 warnings, all tests green before a push.
- Log: fixed words as the message, names and paths as the detail. What a program prints goes to its own file `logs\programs\{id}.txt`, never into Studio's log.
- SFW mode: what a program prints stays closed until "Show it". The steps are fixed words and are shown in both modes.
- One installation at a time in the whole app, the engine's parts included.
- Studio deletes a folder only when this installation has made it (or found it empty), its Windows identity is the noted one, and it was never finished. Renamed first.
- Closing Studio ends it. Nothing begins again by itself.

## Decisions

- **The folder.** Each installation has a home folder that is new or empty, and everything it makes is in there: the SDK puts AI-Toolkit's Python and start scripts beside the repository's folder. The program goes to `{home}\{repository}`.
  The home never has the repository's own name: the SDK strips that name from the path, up to twice, and would install one folder higher. So the proposals are `Toolkit`, `Comfy`, `Forge`, `Automatic1111`, `Fooocus-App`, `ACE-Step`, then `-2`, `-3`.
  A folder the user picks that holds something, is a drive or has that name gets such a folder inside it. The card's folder is the home (`InstallationFolder` looks one level down).
- **Proposed place:** beside the newest installation of the list whose parent folder is there (not a drive's root, else `{drive}\AI`), else `{drive with the most space}\AI`.
- **Sizes** are measured where the owner has the program (2027-01-02: AI-Toolkit 9.9 GB, ComfyUI 6.6, Forge 8.5) and else estimated: 10.5, 7, 9, 9 (Automatic1111), 7 (Fooocus), 28 GB (ACE-Step with its model). 4 GB more on Windows' drive for pip and uv, as for the engine. The page says "about".
- **The card.** Without an NVIDIA card: ComfyUI can be installed "for the processor alone" and needs that tick; the others get a warning and can be installed.
- **Missing for Windows** is named before the click: Git, Node.js (AI-Toolkit), the Visual C++ runtime (AI-Toolkit, ComfyUI), Python 3.10 (Automatic1111, from python.org). Their setup programs are never ended in the middle (`ProgramRunner.IsSetup`): python.org's is added there.
- **Which catalog entries are programs:** released, not legacy, for the Installer, without models and workflows, with an address; one for each kind. For ComfyUI the entry `1f0a3aef-15d9-4b8a-80dc-b03f318e414f`, else the first by name.
- **Success is checked:** after the SDK says so, the folder must hold a program of that kind Studio can start. Parts that failed without stopping it (Triton, a custom node) are named on the card.
- **Try again** begins anew. What lies there is deleted without a question, unless files in it are newer than the end of the last try: then the user is asked.
- **The header's search does not narrow page 1 yet**: six tiles need none. It comes with the workloads (#193).

## Files

| File | What |
|---|---|
| `Core/Installations/Installation.cs`, `InstallationFolder.cs` | the kind `AceStep` |
| `Engine/Programs/InstallableProgram.cs` | the public records, `IProgramCatalog`, `IProgramInstaller` |
| `Engine/Programs/ProgramKinds.cs` | the table: short name, what it is for, folder, size, what it needs |
| `Engine/Programs/ProgramSteps.cs` | the SDK's steps in words |
| `Engine/Programs/ProgramCatalog.cs`, `ProgramInstaller.cs`, `ProgramRemoval.cs` | the doors' work |
| `Engine/Installing/InstallTurn.cs` | one at a time |
| `Engine/Catalog/EngineSdk.cs` | also `IProgramSdk` |
| `Electron/Services/Installs/PendingInstalls.cs` | the files of what is not finished |
| `Electron/Services/Installs/Installations.Installing.cs` | the rows, begin, stop, again, remove |
| `Electron/Components/Pages/InstallerManager/NewInstallationPage.razor`, `InstallSettingsPage.razor` | the two pages |

## Review Focus

1. The folder is taken by something else between the offer and the click: nothing is installed, nothing is deleted.
2. The user used a half finished installation by hand and has files in it: "Try again" asks.
3. Studio is ended in the middle of a removal: the next start finishes it and deletes nothing else.
4. Two Studios on one data folder: the second one shows it as under way and neither begins nor removes it.
5. The settings cannot be saved at the end: the finished installation is not lost and never deleted.

## Tasks

### Task 1: ACE-Step is a kind
- [x] Tests (`InstallationFolderTests`): a folder with origin `https://github.com/ace-step/ACE-Step-1.5` and one with `acestep\` are `AceStep`; of `Start-ACE-Step.bat` and `Start-ACE-Step-API.bat` the first is `Best`. Name "ACE-Step", purpose "Makes music".
- [x] RED, code, GREEN, commit.

### Task 2: What can be installed (`IProgramCatalog`)
**Produces:** `InstallableProgram(Guid Id, InstallationKind Kind, string Name, string About, long Bytes, string? Hint)`; `ProgramOffer(InstallableProgram Program, string Folder, string GoesTo, long? FreeBytes, string? CardWarning, bool NeedsProcessorTick, IReadOnlyList<string> AlsoInstalls, string? Problem)`; `IProgramCatalog.ListAsync(ct)`, `.OfferAsync(Guid id, string? folder, string? beside, ct)`.
- [x] `EngineSdkTests`: the seed Studio brings along has exactly the six programs; an entry with a model, a legacy one and one that is not released are none.
- [x] `ProgramCatalogTests` (stand-ins): a folder that holds something, a drive, the repository's own name, a share, a path that is too long; the next free number; no space on the program's drive and on Windows' drive; the card; what is missing for Windows.
- [x] RED, code, GREEN, commit.

### Task 3: One run (`IProgramInstaller`)
**Produces:** `ProgramOrder(Guid ProgramId, string Name, string Folder, bool IsForProcessor)`; `ProgramStep(string Words, int Number, int Of)`; `ProgramEnd(ProgramOutcome Outcome, string? Reason, IReadOnlyList<string> Missing)` with `Done, Stopped, Failed, Cut`; `RunAsync(order, step, line, isAppEnding, ct)`; `RemoveAsync(folder, identity, ct)` → `string?`; `InstallTurn.TakeAsync(who, waits, ct)`.
- [x] `ProgramInstallerTests`: done; failed at a step (the reason names the step in words and why); stopped; cut by the end of Studio (no end in the history); success without a program in the folder is a failure; what failed beside is in `Missing`; the history's run.
- [x] `ProgramRemovalTests` on temp folders: another identity, a link, a drive, a file that is held, a removal that was cut off.
- [x] `InstallTurnTests`; the engine's installation takes the turn for its parts and says for whom it waits.
- [x] RED, code, GREEN, commit.

### Task 4: The cards
**Produces:** `ProgramState.Waiting, Installing, NotInstalled`; `InstallationRow.Installing` (`InstallProgress(int? Seconds, string? Step, int Number, int Of, string? WaitsFor)`); `IInstallations.InstallAsync(InstallDraft)`, `LookAtLeftoverAsync(id)`, `TryAgainAsync(id)`, `RemoveLeftoverAsync(id)`, `EndInstallingAsync()`.
- [x] `InstallingTests`: the row is there at once; steps, lines in its own file; finished → in the settings, same id, the file gone; failed, stopped, cut off; a second one waits; the five of "Review Focus".
- [x] RED, code, GREEN, commit.

### Task 5: The pages
- [x] `NewInstallationPageTests`, `InstallSettingsPageTests`, `InstallationsPageTests`, `ProgramTilesTests`: the six tiles, "You have one", every field filled in, why "Install" is off, the click leads to the list with the console open, the card in each state, "Try again" with and without its question, "Remove what is there…". Every choice has a tooltip. The cards keep their height.
- [x] Look at it in a headless scratch copy (own data folder, stand-in programs) at 1,000 px and wide.
- [x] RED, code, GREEN, commit.

### Task 6: Close
- [x] CLAUDE.md ("Installer Manager: installing a program"), the design's "As built", all tests, push, PR text, three reviews.
