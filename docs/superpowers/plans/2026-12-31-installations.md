# Installations Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans (the session is Opus: inline). Test first in every task.

**Goal:** Register, start and stop the AI programs on this PC, and start AI-Toolkit from the training window.

**Architecture:** What needs no Windows and no page is in Core (`Installations/`): what a folder is, how it is started, where its page is. Starting, finding again and ending is one class behind `IStartedPrograms`
(Electron project, `Services/Installs/`). `IInstallations`, a singleton, puts both together with the list in the settings and is the pages' one door.

**Spec:** `docs/superpowers/specs/2026-12-31-installations-design.md`

## Global Constraints

- 0 warnings; no new package. xUnit, bunit, FluentAssertions 7.2.2. No test starts a real AI program: only `cmd.exe` with harmless scripts in temp folders.
- Log through `LoggerNotes`; names and paths only as detail. A program's output never goes into it.
- Nothing asks the disk, the network or Windows' process list on a page's thread. `IInstallations.Changed` comes from any thread.
- No name of the owner's folders in code, tests or documents beyond what the issue says.

## Tasks

### 1. What a folder is (`Core/Installations/`)
- `InstallationKind { Other, AiToolkit, ComfyUi, Forge, Automatic1111, Fooocus, InvokeAi, SwarmUi, FluxGym }`; `InstallationKinds.Name(kind)`, `.Purpose(kind)`.
- `sealed record Installation(string Id, string Name, string Folder, InstallationKind Kind, string? Script, bool IsForTraining)`. `Script` is relative to the folder (`..` allowed one level up: ComfyUI's standalone); null: started directly (AI-Toolkit only).
- `InstallationFolder.Look(folder) → FolderLook(Kind, IReadOnlyList<string> Scripts, bool CanStartDirectly, string? Pictures)`. Kind by git remote (`.git\config`, also one folder down), then signature files, as the old app's dialog; Forge before Automatic1111. Scripts best first; refused ones never in the list.
- `InstallationFolder.ToolkitRoot(folder)`: the folder or a direct subfolder with `toolkit\` and `run.py`.
- Tests: each kind by remote and by files; folder above; refused scripts; `--output-directory`; an unreadable folder is "Other", never an exception.

### 2. How it is started and where its page is
- `LaunchPlan.For(installation) → LaunchCommand(File, Arguments, Folder, Variables)`, or throws `InstallationException(sentence)`: folder gone, script gone, no Node.js.
- `ProgramOutput.AddressIn(text)`: the first local address; `0.0.0.0` becomes `127.0.0.1`; only local hosts. `ProgramOutput.Clean(text)`: no terminal codes, of a line rewritten with CR only its last state.

### 3. The list in the settings
- `StudioSettings.Installations`, `OldInstallationsSettled`; `EditInstallationsAsync(edit)` like the folder lists, `SaveOldInstallationsSettledAsync()`. An unknown kind is read as Other and written back as it was.

### 4. `IStartedPrograms` (Windows)
- `Start(id, command, logFile)`, `IsRunning(id)`, `End(id)`, `RunsFrom(folders)`. Named job, no kill-on-close, handle inherited by the program alone (handle list), output file shared for reading.
- Tests with `cmd.exe`: runs on when everything of ours is disposed and is found again by a new instance; End ends grandchildren; the output is in the file; a second Start of the same id refuses; a path with blanks, `&` and `%` works.

### 5. `IInstallations`
- `Current: InstallationsState(IReadOnlyList<InstallationRow> Rows, bool IsKnown, string? Problem)`; `InstallationRow(Installation, ProgramState State, string? Address, string? Said)`; `ProgramState { Off, Starting, Running, Elsewhere, Ended }`.
- `LookAsync`, `StartAsync(id)`, `StopAsync(id)`, `AddAsync`, `ChangeAsync`, `RemoveAsync`, `UseForTrainingAsync`, `ForTraining`, `ReadOutputAsync(id)`.
- It looks every second while one starts, every five while one runs, and not at all otherwise.
- "Ended": it stopped by itself. Before its page ever answered: "It ended before its page was there."

### 6. The old app's list (`Data/Legacy/LegacyInstallations`)
- Read-only through `ReadOnlyDatabase`; the table is optional; `IsAppManaged` and the core type are left out. A run with a data folder of its own never reads the usual place.

### 7. Pages
- `/installer-manager` = Installations, `/installer-manager/history` = History, `/installer-manager/programs/{id}` = what it writes (the console since issue 170). `InstallationDialog` for adding and editing. The shell opens `http` addresses of this PC only (`OpenLocalPageAsync`).

### 8. The training window
- In place of "Start it, then come back here": Start / Starting / why it did not start, and it asks AI-Toolkit again by itself when it runs. The boxes keep their text.

### 9. CLAUDE.md, full tests, a look at 1,000 px and 1,280 px, a real run with made-up programs, PR, three review rounds.

## Review Focus
- Studio is closed while a program is starting, and opened again: it has to be "Starting" or "Running", never "Off".
- Two windows, or two Studios, press Start at the same moment: one program.
- An address in the output that is not the program's own page (a download, another PC).
- A folder that is gone, on a drive that is away, or slow.
- A Stop while a training runs, and one that cannot tell whether it does.
