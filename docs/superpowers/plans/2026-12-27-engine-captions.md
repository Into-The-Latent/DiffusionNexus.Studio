# The Engine, and Captions for Datasets: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: `superpowers:executing-plans`, inline (the owner's rule for an Opus session). The review at the end goes
> to a fresh Opus subagent at high effort that gets this plan and the diff. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Studio installs, runs and removes a ComfyUI of its own, and writes the captions of a dataset with it.

**Architecture:** A new project `DiffusionNexus.Studio.Engine` holds everything that knows the Installer SDK, ComfyUI or `nvidia-smi`. It has two doors, `IEngine` (what is
installed, what runs) and `ICaptionWriter` (one run in the whole app). Both are singletons with an immutable `Current` and a `Changed` event, like `IPictureChecks`. The SDK lives in a container
of its own inside the project. The pages only draw `Current`. Rules for texts are pure code in Core.

**Tech Stack:** .NET 10, Blazor Server in Electron.NET, Installer SDK 2.8.1 (`Services`, new `Catalog`), xUnit, bunit 2.15.2, Moq, FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-27-engine-captions-design.md` (approved 2026-12-27). It is the authority; this plan says where things go and what proves them.
**Look:** `.superpowers/brainstorm/engine-captions/` (not in git), layout B. **Branch:** `feature/engine-captions`. One issue, one PR into `main`; nobody merges without the owner's word.

## Global Constraints

- `dotnet build DiffusionNexus.Studio.slnx` with 0 warnings and green tests before every commit. Stage files by name. Commit and push after each task, with `gh auth switch --user Into-The-Latent` in
  the same command as the push.
- **Every task brings its lines of the design's log table and their test** (`TestLog`: the line is there, its level is right, `NoMessageHolds` the names). Message = fixed words and numbers, all from outside in the detail.
- No real installation, no real engine and no download in a test or while building. The first real one needs the owner's word for that run (Task 9).
- `DIFFUSIONNEXUS_STUDIO_DATA` set: engine folder, input folder and catalog are below it. No test touches `StudioPaths`' real folder, the network, `nvidia-smi` or the user's Git settings.
- No test depends on the PC's speed: `ManualClock` for every time limit, `Wait.Until` for what runs beside the test.
- Resolving a service does nothing. What starts by itself is started in `Program.cs` through `StartUp.RunAsync`.
- One search box, one `Dialog` frame, one `Toast` per page, `shell.js` the only JavaScript file, CSS in `wwwroot/app.css`, nav entries only in `NavItems.cs`.
- New package: `DiffusionNexus.Installer.SDK.Catalog` 2.8.1 only. After it: `pwsh Scripts/Generate-ThirdPartyNotices.ps1`, and `-Check` passes.
- Numbers from the design, verbatim: `compute_cap` 7.5, 8 GB, driver 580; 120 s to become ready; 10 min idle; 10 s for a stop; 5 min without an answer; three failures in a row; 1,280 px; ctx 4,096, answer 1,024;
  instruction 4,000 characters; 1.5 GB on top of the files; one Debug line per 2 s; last 50 lines.

## Review Focus

1. **The engine's drive is off when Studio starts:** the page says the folder cannot be found and offers to look again; it is not "not installed", and nothing is deleted or written. (Task 5)
2. **Three pictures in a row that Studio itself cannot read** (0 bytes, half copied): each is counted as failed and the run goes on. Only failures of the engine count towards the three that end it. (Task 6)
3. **The PC sleeps during a run:** the time asleep is not "no answer for 5 minutes"; the run goes on with the same picture. (Task 6)
4. **Folders and files with umlauts, spaces or emoji** (`E:\Künstliche Bilder`): the engine only ever sees plain names in its input folder, and every path in a command line is quoted. (Tasks 4 and 6)
5. **The user removes the engine's folder in the Explorer** while Studio runs: the next start or run says that the folder is gone and does not wait 120 s. (Task 4)

## Files

| File | Responsibility |
|---|---|
| `src/…Core/Datasets/CaptionText.cs`, `CaptionStyles.cs` (new) | The instruction, the finished caption, the word all captions begin with; the seven styles |
| `src/…Core/Datasets/DatasetCaptions.cs`, `DatasetEditor.cs` | `SaveIfStill`, `SaveCaptionIfStillAsync` |
| `src/…Core/Settings/StudioSettings.cs`, `JsonStudioSettingsStore.cs` | `engineFolder`, `captionDialog` |
| `src/…Engine/Machine/` (new): `ChildProcesses`, `ProgramRunner`, `EngineOutput`, `GraphicsCards`, `GraphicsMemory`, `GpuCounters` | Processes that end with Studio, what they print, the card and its memory |
| `src/…Engine/Catalog/` (new): `EngineSdk`, `EngineEntry`, `CaptionModel`; `Assets/Catalog/` | The SDK's own container, the catalog's entry, the model's files |
| `src/…Engine/Running/` (new): `EngineProcess`, `ComfyClient`, `CaptionJob`; `Assets/caption.json`, `Assets/test.png` | The engine as a process, its HTTP interface, one picture's job |
| `src/…Engine/Installing/` (new): `EngineCheck`, `EngineNote`, `RetryPlan`, `EngineInstaller`, `EngineRemoval` | The seven steps, "Try again", uninstall |
| `src/…Engine/IEngine.cs`, `EngineState.cs`, `EngineHost.cs` (new) | The first door: one state for the pages |
| `src/…Engine/Captions/` (new): `ICaptionWriter`, `CaptionRun`, `CaptionWriter` | The second door |
| `src/…Electron/Services/Engine/EnginePictures.cs` (new) | The small copy of a picture (SkiaSharp stays in this project) |
| `src/…Electron/Components/Pages/Engine/` (new): `EnginePage`, `EngineSteps`, `SetUpEngineDialog`, `UninstallEngineDialog` | The page and its dialogs |
| `src/…Electron/Components/Engine/EngineFooterCell.razor` (new), `ShellFooter.razor`, `NavItems.cs` | The state on every page |
| `src/…Electron/Components/Pages/Datasets/` : `WriteCaptionsDialog`, `CaptionRunBar`, `CaptionEngineBlock` (new); `VersionView`, `CaptionsStep`, `CaptionBox`, `DatasetSidePanel` | Captions |
| `Scripts/CatalogRelease.ps1`, `Update-CatalogSeed.ps1`, `Test-CatalogSeed.ps1` + tests (from the installer repo) | The catalog Studio brings along |

---

### Task 1: The caption's text, and a save that never overwrites (Core)

**Files:** create `CaptionText.cs`, `CaptionStyles.cs`; modify `DatasetCaptions.cs`, `DatasetEditor.cs`, `StudioSettings.cs`, `JsonStudioSettingsStore.cs`, the three store fakes. Tests beside the existing ones in `tests/…Core.Tests/Datasets/` and `Settings/`.

**Interfaces (produces):**
```csharp
public static class CaptionText
{
    public const int MostInstruction = 4000;
    public static string Instruction(string instruction, int? mostWords);            // + " Use at most 40 words."
    public static string Finish(string answer, string trigger, string leaveOut);     // words removed as whole words in any case, white space to one blank, trigger first
    public static string CommonFirstWord(IEnumerable<string> captions);              // "" unless every caption begins with the same single word and a comma
    public static int Words(string text);
}
public sealed record CaptionStyle(string Name, string Instruction);
public static class CaptionStyles
{
    public const string Own = "Own instruction";
    public static IReadOnlyList<CaptionStyle> All { get; }                           // the seven of the mock-up's data.js, verbatim; the first is the preset
    public static string NameOf(string instruction);                                 // a style's name when the text is exactly its text, else Own
}
public sealed record CaptionDialogSetting(string Instruction, int? MostWords, string LeaveOut) { public static CaptionDialogSetting Default { get; } }
// StudioSettings: string? EngineFolder = null, CaptionDialogSetting? CaptionDialog = null (never null when read, like GalleryView)
Task SaveEngineFolderAsync(string? path, CancellationToken ct = default);            // key engineFolder, null removes it
Task SaveCaptionDialogAsync(CaptionDialogSetting setting, CancellationToken ct = default);   // key captionDialog { instruction, mostWords, leaveOut }
// DatasetEditor
public Task<bool> SaveCaptionIfStillAsync(DatasetMedia media, string text, string expected, CancellationToken ct = default); // false: it held another text, nothing was written
```

- [ ] Failing tests. `CaptionText.Finish` as a theory: trigger only; trigger already first (not doubled); word inside another word stays (`art` in `party`); two words `a photo of`; `.` and `(` in a word to leave out are literal; punctuation left behind (`", ,"` → `","`, a leading `, ` goes); empty answer stays empty.
  `CommonFirstWord`: `["p0gr355, a", "p0gr355, b"]` → `p0gr355`; one without → `""`; `"a red car, …"` twice → `""` (more than one word); no captions → `""`; empty captions are ignored.
- [ ] Failing tests for `SaveCaptionIfStillAsync`: writes when the file holds `expected`; writes when there is no file and `expected` is empty; a changed file stays byte for byte and the answer is `false`; an emptied file (user emptied it, `expected` was a text) stays;
  a picture whose file is gone throws `DatasetFileException` and writes nothing; two calls at once with the same `expected` give one `true`.
- [ ] Failing tests for both settings: round trip, missing key = default, unusable value = default of that part, `null` folder removes the key, other keys stay.
- [ ] Implement, build, `dotnet test tests/DiffusionNexus.Studio.Core.Tests`, commit `feat: the text of a caption, and a save that never overwrites the user's`.

### Task 2: Processes that end with Studio, and the graphics card (Engine)

**Files:** create the two projects (in `DiffusionNexus.Studio.slnx`, `InternalsVisibleTo` for `…Engine.Tests` and `…Electron.Tests`), `Machine/*`. Tests in `tests/…Engine.Tests/Machine/`.

**Interfaces (produces):**
```csharp
/// One job object (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE) for all children of this Studio; Windows ends them when Studio's last handle goes, also after a crash.
internal sealed class ChildProcesses : IDisposable { public void Add(Process process); }
/// The SDK's way to run anything. As its ProcessRunner (output, carriage returns, encoding, timeout = failed result, cancel = kill the tree and throw), plus: every child is in the job, every line goes to the output.
internal sealed class ProgramRunner(ChildProcesses children, EngineOutput output) : IProcessRunner
/// Collects what a program prints: colour codes off, the last 50 lines kept, one Debug line "The installer wrote 214 lines" per 2 s at most.
internal sealed class EngineOutput(ILogger log, string who, TimeProvider clock) : IDisposable { void Add(string line); string? Last { get; } void Flush(); }
public sealed record GraphicsCard(int Index, string Name, long MemoryBytes, string Driver, Version Compute);
public sealed record CardAnswer(IReadOnlyList<GraphicsCard> Nvidia, IReadOnlyList<string> Others, bool DriverMissing);
internal interface IGraphicsCards { Task<CardAnswer> LookAsync(CancellationToken ct); }
public sealed record CardVerdict(GraphicsCard? Card, string? Problem)            // Problem: the sentence of the dialog; null: it fits
{ public static CardVerdict Of(CardAnswer answer); }                              // the best card is the one with the most memory
public sealed record MemoryUser(string Program, long Bytes);
public sealed record CardMemory(long FreeBytes, IReadOnlyList<MemoryUser> Programs);
internal interface IGraphicsMemory { Task<CardMemory?> LookAsync(GraphicsCard card, CancellationToken ct); }   // null: nobody knows
```
`nvidia-smi`: `--query-gpu=index,name,memory.total,driver_version,compute_cap --format=csv,noheader,nounits`, from `System32`, else from `PATH`, 10 s limit. Other cards: `EnumDisplayDevicesW` (`PCI\VEN_10DE` without an answer = driver missing).
Programs' memory: PDH through P/Invoke with English counter names (`PdhAddEnglishCounterW`, `\GPU Process Memory(*)\Dedicated Usage`), the process number out of the instance name, only those over 200 MB, the engine's own left out.

- [ ] Failing tests: parsing (`24564`, a name with a comma, `[N/A]`, two cards, empty output, exit code 9); `CardVerdict` for each row of "Which cards" including exactly 7.5, exactly 8,188 MiB (what an 8 GB card reports) and driver `579.99` / `580.10`; two cards → the larger; the instance name `pid_1234_luid_0x…_phys_0`.
- [ ] Failing tests for `ProgramRunner` with `cmd /c`: output and error lines, exit code, timeout gives −1 and no exception, cancel throws and the child is gone, `ü` with UTF-8, a carriage return splits when asked.
  For `ChildProcesses`: a `cmd` that started a `ping` is gone with its child after `Dispose` (wait for the exit event, no time asserted).
- [ ] Failing tests for `EngineOutput` with `ManualClock`: 200 lines in one second are one Debug line with number and lines; `\u001b[31m` is gone; `Last` has 50 of 80; `Flush` writes the rest; nothing printed = no line.
- [ ] Implement, build, test, notices check, commit `feat: processes that end with Studio, and what the graphics card can do`.

### Task 3: The catalog Studio brings along, and the caption model

**Files:** `Catalog/EngineSdk.cs`, `EngineEntry.cs`, `CaptionModel.cs`, `Assets/Catalog/{catalog.zip,manifest.json}`, `Scripts/…`, `.github/workflows/release.yml`; package `…SDK.Catalog` 2.8.1, `…SDK.Services` → 2.8.1 in `…Downloads.csproj`. In the catalog repo: `workloads/engine-captions/workload.json`.

**Interfaces (produces):**
```csharp
public sealed record EngineEntry(InstallationConfiguration Configuration, string? WheelUrl, string? WheelName, int CatalogVersion, string CatalogCommit, IReadOnlyList<ModelSize> Sizes);
public sealed record ModelSize(int CardGigabytes, Uri Model, Uri Projector);     // the links of the entry's two downloads, by VramProfile
internal interface IEngineSdk
{
    Task<EngineEntry?> EntryAsync(CancellationToken ct);                          // id 450db240-24f8-4372-a16f-03a624c49b19; null: this catalog has none
    bool HasGit { get; }  bool NeedsVcRuntime { get; }
    Task<InstallationResult> InstallAsync(EngineEntry entry, string root, Action<InstallationProgress> step, Action<InstallReportEntry> row, Action<string> line, CancellationToken ct);
    Task ForgetSafeDirectoryAsync(string comfyFolder, CancellationToken ct);
}
public sealed record ModelFiles(string Model, string Projector);
public sealed record ModelAnswer(ModelFiles? There, IReadOnlyList<DownloadRequest> ToFetch, long BytesToFetch, long BytesOfAll, string Name, string? Problem);
internal interface ICaptionModel
{
    Task<ModelAnswer> LookAsync(EngineEntry entry, long cardBytes, string engineFolder, CancellationToken ct);
    Task<ModelFiles> FetchAsync(ModelAnswer answer, Action<long, long> progress, CancellationToken ct);  // through IDownloads, as TaggerFiles: pause on cancel, resume when asked again
}
```
- The SDK's container: `IProcessRunner` = `ProgramRunner`, `GitService`, `PythonService`, `AddInstallationServices`, `InstallationOrchestrator`, `AddDiffusionNexusCatalog` with `InstalledCatalogPath` = `<data>\catalog\v{number}-{commit, 12}` (other `v*` folders there are deleted) and `LocalOverridePath` from `DIFFUSIONNEXUS_CATALOG_PATH`. Built at the first question, never when resolved.
- Installation through `IInstallationOrchestrator.InstallAsync`, as the installer's `InstallSession` does; `Configuration.Paths.RootDirectory = root`. Options as in the design.
- Safe directory: `git config --global --get-all safe.directory` / `--fixed-value --unset-all safe.directory <folder>` through the `ProgramRunner`, only the engine's own folder, `/` and `\` alike.
- The link of the largest `VramProfile` that is not more than the card's; a card of 8 GB reports 7.99, so gigabytes are rounded.
- The seed embedded now is the latest stable release (it has no entry yet): the pages then say "This Studio brought no engine along." `Test-CatalogSeed.ps1` gets `-RequireWorkload <id>`, and `release.yml` runs it: **Studio cannot be released before the catalog is.**

- [ ] Write the catalog's entry (new GUIDs for downloads and links, sizes 8/12/16/24/32) and validate it: `dotnet run --project E:\Repos\DiffusionNexus.Installer.SDK\DiffusionNexus.Installer.SDK.Catalog.Tool -- validate E:\Repos\DiffusionNexus.Catalog`. Copy the entry and the shared files it needs to `tests/…Engine.Tests/TestData/Catalog/` for the tests.
- [ ] Failing tests: the entry of the test catalog has ComfyUI unpinned, one node pack, a wheel address with `cu130`, sizes for 8/12/16/24/32; **CUDA 13.0 of the entry = the table of `CardVerdict`** (a changed version fails with "look at Which cards"); a catalog without the entry → `null`; an older `v*` folder is deleted, a foreign folder is not.
- [ ] Failing tests for `CaptionModel`: which size for 8, 11.99, 12, 16, 24 and 48 GB; one there in a subfolder of an enabled folder; a disabled folder is not looked in; the smaller size that is there beats a download; model there and projector missing → one download; wrong size (half a file) is not there; Hugging Face silent → the name is enough, and nothing there → `Problem`; the request (`StudioTool`, target `ComfyUI\models\LLM`, `AskedBy = "Engine"`, key per file); cancel pauses; a failed or cancelled download is a sentence.
- [ ] Failing script tests, taken over with the scripts; new: `-RequireWorkload` present and missing.
- [ ] Implement, build, all tests, notices, commit `feat: the catalog Studio brings along, and the caption model's files`. Commit the entry on the catalog repo's `main` only after `validate` is clean.

### Task 4: The engine as a process, and its HTTP interface

**Files:** `Running/EngineProcess.cs`, `ComfyClient.cs`, `CaptionJob.cs`, `Assets/caption.json`, `Assets/test.png` (drawn by a script, no foreign picture).

**Interfaces (produces):**
```csharp
public enum EnginePower { Off, Starting, On, Stopping }
internal interface IEngineProcess
{
    EnginePower Power { get; }  string? Problem { get; }  int? ProcessId { get; }  event Action? Changed;
    Task<IComfyClient> NeedAsync(CancellationToken ct);          // starts it when it is off; many callers, one start
    IDisposable Work();                                          // no idle stop while one is held; 10 min after the last
    Task StopAsync(StopReason reason);                           // also during a start; ByUser, Idle, AppEnd, Hung, Uninstall
    string? LastLines { get; }
}
internal sealed record EngineStart(string Python, string ComfyFolder, string InputFolder, int CardIndex, int CardCount);
internal interface IComfyClient
{
    Task<bool> IsReadyAsync(CancellationToken ct);
    Task<bool> KnowsNodeAsync(string node, CancellationToken ct);
    Task<string> QueueAsync(JsonObject workflow, CancellationToken ct);                  // the prompt's id; a refusal (node_errors) is a ComfyException with its text
    Task<ComfyAnswer?> AnswerAsync(string id, CancellationToken ct);                     // null: not finished
    Task InterruptAsync(string id, CancellationToken ct);
}
internal sealed record ComfyAnswer(string? Text, string? Error);
internal static class CaptionJob
{
    public static readonly string[] Nodes;                                               // LoadImage, SimpleQwenVLggufV2, PreviewAny, SimpleQwenUnload
    public static JsonObject Describe(string picture, string instruction, uint seed, ModelFiles model);
    public static JsonObject Unload();
}
```
- The configuration in `config_override` (JSON as a string): `model_path`, `mmproj_path`, `chat_handler: qwen3`, `n_ctx: 4096`, `max_tokens: 1024`, `image_max_tokens: 1600`, `temperature: 0.3`, `repeat_penalty: 1.1`, `streaming_mode: true`; `mode: keep_vram`, both presets `None`, `unload_all_models: false`.
- `Unload` is `SimpleQwenUnload` (`target: all`). It needs something at its input `input`: a `LoadImage` of the test picture, which always lies in the input folder as `studio-test.png`. `PreviewAny` stands behind it, because ComfyUI runs only what leads to an output.
- A text that begins with `❌` or holds `[ERROR]` in its first line, or an empty one, is an `Error`; so is a history whose `status.status_str` is `error`.
- Environment: `HF_HUB_USER_AGENT_ORIGIN=diffusion-nexus-engine`, `PYTHONUTF8=1`, `CUDA_DEVICE_ORDER=PCI_BUS_ID`, `CUDA_VISIBLE_DEVICES` only with several cards. Python and the folders by full path, quoted.

- [ ] Failing tests for `EngineProcess` with a stand-in for the program and the client: ten `NeedAsync` at once start one program; ready after some polls; 120 s without an answer → failed, the program is ended, the line has the last 50 lines; it exits while starting → failed at once; a stop during a start ends it and the waiting callers get a cancel, not an error; an exit nobody asked for sets `Off` and writes the warning; 10 min after the last `Work` it stops, a held `Work` keeps it on; port never 8188; folder gone → a sentence at once; arguments for a folder with a blank and an umlaut.
- [ ] Failing tests for `ComfyClient` with a stub handler and answers in ComfyUI's form; for `CaptionJob`: the JSON's nodes, links, seed and paths with backslashes; the errors above.
- [ ] Log lines of `EngineProcess` with levels; `NoMessageHolds` the folder.
- [ ] Implement, build, test, commit `feat: the engine as a process that ends with Studio`.

### Task 5: Checking, installing, trying again, removing

**Files:** `Installing/*`, `IEngine.cs`, `EngineState.cs`, `EngineHost.cs`, `EngineServiceCollectionExtensions.cs` (`AddStudioEngine()`), `Program.cs`, `DependencyInjectionTests.cs`.

**Interfaces (produces):**
```csharp
public enum EngineStage { NotLooked, None, Installing, Stopped, Ready, FolderGone }
public sealed record EngineState(EngineStage Stage, EnginePower Power, CardVerdict? Card, InstallState? Install, EngineInstalled? Installed, string? Problem);
public sealed record InstallState(int Step, IReadOnlyList<TimeSpan?> Took, DateTimeOffset StepSince, long BytesDone, long BytesOfAll, string? Problem, bool IsStopping); // Step 1..7
public sealed record EngineInstalled(string Folder, long Bytes, string? ComfyVersion, ModelFiles Model, string ModelName, bool ModelIsThere);
public sealed record EngineOffer(CardVerdict Card, string Folder, long FreeBytes, long EngineBytes, string ModelName, long ModelBytes, string? ModelIsAt, bool NeedsGit, bool NeedsVcRuntime, string? Problem);
public sealed record EngineContents(string Folder, IReadOnlyList<(string Part, long Bytes)> Parts, int OtherFiles, long OtherBytes);
public interface IEngine
{
    EngineState Current { get; }  event Action? Changed;
    Task StartAsync(CancellationToken ct = default);                    // once, at app start: note, card, and an installation that was in step 6 goes on
    Task<EngineOffer> OfferAsync(string? folder, CancellationToken ct = default);
    void Install(EngineOffer offer);  void TryAgain();  void StopInstalling();  void FetchModel();
    Task<EngineContents> LookAtContentsAsync(CancellationToken ct = default);
    Task<string?> RemoveAsync(CancellationToken ct = default);          // null: gone; else what Windows kept
    Task TurnOnAsync();  Task TurnOffAsync();  Task LookAgainAsync();
}
internal sealed record EngineNote { int Step; NoteEnd End /* Running, Stopped, Failed, Done */; string? Reason; bool HasComfy; int FailedTests; /* + catalog, model files, sizes, version */ }  // studio-engine.json, written through AtomicFile
internal sealed record RetryPlan(int FromStep, bool RemoveEnvironmentAndNodes, bool RemoveComfy) { public static RetryPlan Of(EngineNote note); }
```
- The SDK's steps to Studio's, always forwards: `GitSetup`, `PythonCheck`, `CloneMainRepository` → 2; `CreateVirtualEnvironment`, `VcRuntimeSetup` → 3; `InstallTorch`, `InstallTriton`, `InstallSageAttention` → 4; the rest → 5. `HasComfy` is noted when a step after the clone begins.
- **Step 5 is done** when the SDK succeeded, its report has no failed row for `InstallLlamaCpp` or for the node pack (the pack loads llama.cpp only when it writes, so knowing its nodes proves nothing about the wheel), and `KnowsNodeAsync` is true for all four.
- Space: 5.1 GB for the engine (measured on the old app's), 4 GB on Windows' drive for pip, the model's bytes; one sum when it is one drive.
- Order of a removal: refuse without the note → stop the engine → take out the `safe.directory` line → rename to `<name>.deleting-<number>` → delete → clear the setting.

- [ ] Failing tests, one class per part, with stand-ins for `IEngineSdk`, `IEngineProcess`, `ICaptionModel`, `IGraphicsCards`, `IFreeSpace`: the offer (each card problem, each drive short, a folder that holds something, one drive for all, model there, git missing); the seven steps in order with their state; the SDK's success with a failed llama.cpp row; a missing node; Triton failed = warning; a test caption of `"…"` or an error = step 7 failed.
- [ ] `RetryPlan` as a theory over the table of the design, plus: twice failed in step 7 keeps the model and `ComfyUI`; a stop in step 2 after a removal. What is removed on disk for each, with a model in `ComfyUI\models\LLM` that stays.
- [ ] Studio closed in each step: a new `EngineHost` on the same folder says `Stopped` with the step; in step 6 it goes on by itself and step 7 follows; the drive gone → `FolderGone`, nothing written; `LookAgainAsync` finds it.
- [ ] Removal: a folder without the note, with a note of another program, a drive root and the user's own ComfyUI are refused; other files are counted; a locked file is named; a run in the way refuses.
- [ ] Log lines of `EngineInstaller`, each with its level; one failure = one Error; the SDK's warnings stay Debug lines.
- [ ] `Program.cs`: `AddStudioEngine()` and `StartUp.RunAsync(app.Services, "Looking at the engine", …)`; the engine ends in `IHostApplicationLifetime.ApplicationStopping`. `DependencyInjectionTests` green.
- [ ] Implement, build, all tests, commit `feat: the engine's installation, trying again and removal`.

### Task 6: Writing the captions

**Files:** `Captions/*`, `src/…Electron/Services/Engine/EnginePictures.cs`.

**Interfaces (produces):**
```csharp
public sealed record CaptionWish(string Instruction, string Trigger, int? MostWords, string LeaveOut);
public sealed record CaptionTarget(DatasetMedia Media, string Text);                      // Text: what its file held when the user pressed the button
public sealed record CaptionOrder(string Dataset, DatasetVersion Version, IReadOnlyList<CaptionTarget> Targets, CaptionWish Wish);
public enum CaptionStep { Waiting, Writing, Written, Skipped, Failed }
public sealed record CaptionEntry(CaptionTarget Target, CaptionStep Step, string? Text, string? Why, bool IsTakenBack);
public enum CaptionRunEnd { None, Done, Stopped, Failed }
public sealed record CaptionRun(int Id, CaptionOrder Order, IReadOnlyList<CaptionEntry> Entries, CaptionRunEnd End, bool IsStopping, TimeSpan Took, TimeSpan? Left, string? Problem);
public interface ICaptionWriter
{
    CaptionRun? Current { get; }  event Action? Changed;
    bool IsRunning { get; }
    Task<CardMemory?> TooFullAsync(CancellationToken ct = default);                       // null: enough, unknown, or "Write anyway" was said
    void WriteAnyway();
    bool Start(CaptionOrder order);                                                       // false: one is running
    void Stop();
    Task<string> TryAsync(DatasetMedia media, CaptionWish wish, CancellationToken ct);    // throws CaptionException with a sentence; saves nothing
    Task<(int Back, int Kept)> TakeBackAsync(CancellationToken ct = default);
    void Dismiss();
    IDisposable Typing(string mediaPath);                                                 // the cursor is in this picture's box, in any window
}
public interface IEnginePictures { Task<bool> CopyAsync(DatasetMedia media, string target, int longSide, CancellationToken ct); }  // false: it cannot be read
```
- One loop in one task. A picture's turn: cursor in its box → to the end of the run (once); `File` no longer holds `Text` → skipped; copy as `studio-<number>.png`; `QueueAsync`; ask every 300 ms; finish the text; `SaveCaptionIfStillAsync`; delete the copy.
- "No answer for 5 minutes" adds up the waits, each counted with 2 s at most: a PC that slept does not use it up.
- Failures that count towards the three: the engine's. A copy that cannot be made is the picture's.
- Two targets with one caption file: the caller merges them; the writer checks it too (the second is skipped).

- [ ] Failing tests with a stand-in engine, a real dataset folder and `ManualClock`, one per sentence of "Writing the captions": typed before its turn, cursor in the box (end of the run; still there → skipped), typed while it is written, emptied by the user, a save by the user in the same moment, a changed file after the run; twins; error text, empty text; Stop between and during a picture, Stop the engine does not hear (10 s → `StopAsync(Hung)`); 5 minutes; asleep; engine ends once (same picture again) and twice; three engine failures; three unreadable pictures; the version's folder gone; take back with one changed since; second `Start` refused; unload after the end, a stop and a failure; the copies are gone afterwards; the folder is emptied at the start; time left only after the second picture.
- [ ] Failing test for `EnginePictures`: a picture of 3000 × 1000 turned by EXIF becomes 427 × 1280; a small one keeps its size; 0 bytes → `false`.
- [ ] Memory: too full, enough, nobody knows (log line), "Write anyway" holds.
- [ ] Log lines of `CaptionWriter` with levels; no dataset, file, style text or caption in a message.
- [ ] Implement, build, all tests, commit `feat: writes captions with the engine`.

### Task 7: The Engine page, the footer and the two dialogs

**Files:** `Components/Pages/Engine/*`, `Components/Engine/EngineFooterCell.razor`, `ShellFooter.razor`, `NavItems.cs`, `wwwroot/app.css`, `EngineWords.cs` (sentences shared by page, footer and block). Tests `tests/…Electron.Tests/Components/Engine/` with a `FakeEngine` in `Support/`.

**Interfaces (consumes):** `IEngine`, `IDesktopShell` (folder picker, `OpenFolderAsync`), `ConsolePanelState`. **Produces:** `<SetUpEngineDialog OnClose />` used by Task 8, `EngineWords.Cell(EngineState)`, `FakeEngine`.

- [ ] Failing bunit tests: the page for each stage (none, seven steps while installing with "Stop", stopped with its three buttons, ready with facts and "Start"/"Stop", folder gone with "Look again", model gone with "Fetch it"); "Show in the Console" opens the drawer at the errors; the set-up dialog (fits; each problem without "Install"; both drives; git and VC++ sentences; "nothing to download"; changed folder asks again; a slow answer for an old folder is dropped); uninstall names parts and other files and is off during a run; footer cell per state, never a dataset's name; nav entry first in the foot block and found by the search.
- [ ] Implement from `mock.js`/`mock.css` (`.eng-*`), sentences as in the design. Build, all tests.
- [ ] Look at it: Studio with `DIFFUSIONNEXUS_STUDIO_DATA` in the scratchpad, started by hand on a free port, pictures of each state through a hidden browser at 1000 × 650 and 1400 × 900. No installation is started.
- [ ] Commit `feat: the Engine page, its state in the footer and its dialogs`.

### Task 8: Captions in the dataset

**Files:** `WriteCaptionsDialog.razor`, `CaptionRunBar.razor`, `CaptionEngineBlock.razor` (new), `VersionView.razor`, `CaptionsStep.razor`, `CaptionBox.razor`, `DatasetSidePanel.razor`, `DatasetPictureItem.cs`, `app.css`. Tests beside the existing ones, `FakeCaptionWriter` in `Support/`.

- `VersionView` owns the connection: it makes the order (pictures only, one per caption file, `SavedCaption` as `Text`), listens to `ICaptionWriter.Changed`, takes each new text with `TakeCaption`, refreshes the list's counts, and saves the user's open text before a run begins.
- `CaptionBox` gets `OnTyping` (`@onfocus`/`@onblur` → `Typing`), used in the Captions step and the viewer, `IsLocked` while its picture is written, and "Write" only where `OnWrite` is set.
- The dialog saves `CaptionDialogSetting` when "Write" or "Try it" is pressed.

- [ ] Failing bunit tests: the block for each row of its table; the dialog's three choices with numbers, "replaces 6 captions", videos left out, twins counted once, style ↔ text ↔ "Own instruction", 4,000 characters, trigger word preset, button "Write 14 captions" / "Write 1 caption" / off at 0; "Try it on this one" shows and saves nothing, closing the dialog ends it; the memory question; the bar while writing, stopping, at the end, with "Show" and "Take them all back"; another version's page shows no bar and an off button that says why; "Write" on one box; a locked box; a new text is one Undo step; the viewer has no "Write"; SFW mode shows nothing of an NSFW version's run.
- [ ] Implement from `mock.js`/`mock.css` (`.cw-*`). Build, all tests, look at it as in Task 7 with a dataset of drawn pictures.
- [ ] Commit `feat: writes the captions of a dataset`.

### Task 9: Papers, review, the first real run, the PR

- [ ] `docs/third-party-licenses.md` (the engine is not in the setup; what is fetched and its licences), `CLAUDE.md` (section "The engine": the two doors, the process rules, who may delete, the catalog, the log lines), `README.md` if it lists features; `Scripts/README.md` for the catalog scripts. Notices `-Check`.
- [ ] Fresh Opus reviewer, high effort, with plan, design and the diff to `main`. Check every finding, fix the confirmed ones with a test, push.
- [ ] **Only on the owner's word for it:** the first real installation in a folder of its own, with a data folder of its own, on `DIFFUSIONNEXUS_CATALOG_PATH`. It proves the four points of "To be proven first" and the hand tests of the design. What is wrong changes the design first, then the code. Asked for as soon as Task 7 stands, so that it can happen before Task 8 is finished.
- [ ] After the owner released the catalog: `Update-CatalogSeed.ps1`, commit the two files.
- [ ] PR `feat: the engine, and captions for datasets` with `Closes #…`, what was proven by a real run and what was not.

## Out of scope

Everything under "Non-goals" of the design; the catalog page in the settings; the Installer Manager; writing the install history the installer and the old app share.
