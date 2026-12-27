# The engine, and captions for datasets: design

Date: 2026-12-27. Status: waiting for the owner's approval. One issue, one PR.

The owner's order: "build in the app-managed Diffusion Nexus backend engine. First task is supposed to be the captioning for the datasets.
So build in the ComfyUI engine, including the installation." What is marked "owner" is a decision of the owner; everything else is Claude's call
and can be overruled.

## Intent

Studio gets a ComfyUI of its own: Studio installs it, starts it, stops it and removes it, and the user never has to open it. Its first job is to write
the captions of a dataset, on the user's own graphics card. Later work that needs the card (upscaling, inpainting) uses the same engine.

## Goals

- From a dataset without captions to written ones: set up once, then one dialog and one click.
- Before anything is downloaded, Studio says whether it will work on this PC, how big it is and where it goes.
- Every step is in the Unified Console from the first line on, with its time (owner). See "The log".
- Typing captions by hand works as today: before, during and after a run, and without an engine.
- No caption the user typed is ever lost.

## Non-goals

- Captions for videos, another caption model, a queue of several runs, captions from the Gallery or the viewer.
- Updating the engine. Until that exists: uninstall and set up again.
- Taking over the old app's engine, or any ComfyUI the user installed himself (owner: Studio has its own engine).
- A "Catalog" page in the settings. It comes with the Installer Manager.
- AMD and Intel cards, and writing captions on the processor.

## Anti-goals

- "Installed" on the screen for an engine that has not written one caption yet.
- An engine, or a part of its installation, that goes on running after Studio is closed.
- A dataset's or a file's name in the footer, on the Engine page, or in the message of a log line.
- Touching a folder, a Python, a model or a ComfyUI that is not Studio's.

## Approaches

| | What it is | Trade-off |
|---|---|---|
| **A. The Installer SDK and an entry in the catalog** (chosen) | The SDK's installation, which the installer uses too. What belongs into the engine is an entry in the catalog | The owner maintains it in the Catalog Editor like every other workload. Needs a catalog release before the first install |
| B. The Installer SDK and a list in Studio's code | The same installation; versions and links are constants in Studio | No catalog release. A dead link needs a new Studio, and the same facts are kept in two places |
| C. Installation steps of Studio's own | Studio runs git and pip itself | Full control, for instance over the progress of a download. All that the SDK has learned would have to be learned again |

Ruled out: **llama.cpp without ComfyUI.** For captions alone it would be much smaller, with no Python and no PyTorch. But upscaling and inpainting
need ComfyUI, so there would be two engines in the end, and the owner asked for ComfyUI. Also ruled out: copying the old app's installer
code. Its rules are taken over, its classes hang on the old app's database.

Layout: **a dialog** (the owner leans towards it, 2026-12-27); a panel beside the captions was the other one. The engine has **its own page**
(owner), not a place in the Installer Manager.

## What you see

A clickable sample is in `.superpowers/brainstorm/engine-captions/index.html` (not in git), layout B. Where this text and the sample differ, this text counts;
the differences are listed at the end.

### In the Captions step

The side panel begins with one block, and only one of these at a time:

| State | Block |
|---|---|
| No engine | The button "Write captions…". It opens "Set up the engine" |
| Being installed | "Step 4 of 7: PyTorch for your graphics card", a bar, "Show the steps" (leads to the Engine page) |
| The installation stopped | One sentence why, "Try again", "Show the steps" |
| Ready | The button "Write captions…". It opens the dialog |
| A run is going on | The button is off and says "Writing…" |
| No NVIDIA card with 8 GB | "Not possible on this PC", the reason, and that typing works as before |

Each picture's caption box gets "Write" (or "Write again" when there is a text). It writes this one caption with the settings the dialog was left at.

### Set up the engine (dialog)

- **Will it work:** the card and its memory, or what is in the way. With less than 8 GB, or no NVIDIA card, there is no "Install".
- **What is installed, with its size:** ComfyUI, Python and PyTorch; the caption model. When the model is on this PC already: "nothing to download", and where it is.
- **What else happens on this PC**, only when it applies: Git or Microsoft's Visual C++ runtime is missing and gets installed; Windows asks for permission once.
- **Folder:** `DiffusionNexusEngine` on the drive with the most free space, "Change…", and what is free there. The engine always gets a folder of its own: when the
  chosen one holds anything, `DiffusionNexusEngine` is made inside it.
- Not enough space: the sentence says how much is missing and on which drive, and "Install" is off. Windows' own drive is checked as well: pip puts its downloads there first.

### Write captions (dialog)

- **Which pictures:** without a caption (preset), selected in the Images step, all. Each with its number. Where captions get replaced, it says how many.
- **Style:** the old app's seven, each with its text; a changed text is "Own instruction".
- **Trigger word** (comes first), **at most … words**, **words to leave out**.
- **At the right one picture** with "Try it on this one" and "Another picture". What is written there is shown and not saved.
- The button says what it does: "Write 14 captions". Videos in the choice are left out, and the dialog says how many.
- The dialog opens as it was left, app-wide. The trigger word is not kept: when every caption of the version begins with the same single word and a comma, it is that word, else empty.

### While it writes, and after

- A bar above the captions: "Writing 3 of 14 · about 44 s left" and "Stop". The time left comes from the pictures of this run and appears after the second one.
- Each picture says "Waits its turn", "Writing…" or "New · saved". The text appears when the picture is finished.
- The run goes on whatever page is open. One run in the whole app: elsewhere the button says that Studio is writing captions for another dataset.
- At the end: "13 captions written in 56 s", "1 did not work" with "Show", "Take them all back", ✕.

### The Engine page

- Sidebar entry "Engine", first in the block at the foot.
- What it does now, "Start" or "Stop". "It starts by itself when something needs it, and stops 10 minutes after the last work."
- What it can do: "Write captions", with the model and where it is. Later work gets its own line.
- On this PC: folder, size, ComfyUI's version, the card. "Open folder", "Uninstall…".
- While it is being installed: the seven steps with their state, and "Stop". After a failure or a stop: the sentence, "Try again", "Show in the Console", "Remove what is there…".
- The footer's first cell becomes the engine's state on every page, in place of the fixed word "Ready"; a click opens the page.

## The installation

Seven steps for the user. Steps 2 to 5 are one call of the SDK (`IInstallationCoordinator.InstallAsync`); its own steps are mapped to these.

| Step | What happens |
|---|---|
| 1 This PC is checked | Card, memory, driver, space, Git, Visual C++ runtime. Studio asks these itself (`IGpuDetectionService`, `IVcRuntimeDetectionService`, `IGitService`, `nvidia-smi`), so the SDK has no question left to ask in the middle |
| 2 ComfyUI | `GitSetup`, `CloneMainRepository` |
| 3 Python | `PythonCheck`, `CreateVirtualEnvironment`, `VcRuntimeSetup` |
| 4 PyTorch | `InstallTorch`, `InstallTriton`, `InstallSageAttention` |
| 5 The parts that write captions | `InstallRequirements`, `InstallLlamaCpp`, `CloneAdditionalRepositories`, `PostInstall` |
| 6 Caption model | Studio's download queue, never the SDK: so it can be paused, goes on after a restart, and is in the Downloads list |
| 7 First start and a test caption | The engine starts and describes a small picture that comes with Studio. Only a text with words in it makes the engine "installed" |

- The SDK runs its steps in its own order (Git, Python, ComfyUI, environment, …). Studio shows a step as done when all its parts are, and as the current one the first that is not.
- **The SDK's "success" is not enough.** It goes on after a failed llama.cpp wheel or a failed node pack and reports success. Studio reads the report's rows: one of these failed is a failure of step 5.
- **Options:** every model and workflow of the entry excluded, no shortcuts, no `extra_model_paths.yaml`, the wheel's address resolved from the catalog by the entry's `selectedLamaCppWheelId`.
  `RunPreChecksAsync` is not called: on a second attempt it finds ComfyUI's folder and asks whether to switch to another kind of installation.
- **"Try again" never builds on something half finished.** The SDK takes a folder that is there for a finished one: an interrupted clone counts as cloned, a node pack without its packages as installed.
  So Studio notes the step under way in the engine's folder. A new attempt first removes the Python environment and the node packs, and ComfyUI's folder too when its own step did not end; then all steps run again.
  What pip has loaded completely comes from its cache, and a model download goes on where it was. A half-loaded PyTorch starts again.
- **Stop** ends the running step and its processes. What is there stays for "Try again", until "Remove what is there…".
- **Studio closed in the middle:** its processes end with it. At the next start the installation "stopped"; nothing begins by itself.

### The caption model

- Qwen3-VL-8B-Abliterated-Caption-it (Apache-2.0) in four sizes, by the memory of the card. The links are the catalog entry's; the size and the hash come from Hugging Face (`IHuggingFaceOffers.FindAsync`), as for any pasted link.

| Card | Model | Projector | Together |
|---|---|---|---|
| 8 GB | Q4_K_M | Q8_0 | 5.4 GB |
| 12 GB | Q5_K_M | f16 | 6.5 GB |
| 16 GB | Q6_K | f16 | 7.3 GB |
| 24 GB and more | Q8_0 | f16 | 9.2 GB |

- **Studio looks first in the model folders of the settings** (those that are switched on, with their subfolders), by the names of these files. Any of the sizes that fits the card is used from where it is, with a projector
  beside it; a missing one of the two is downloaded. A file counts when its size is the one Hugging Face names; when Hugging Face cannot be asked, the name is enough.
- What is downloaded goes to `ComfyUI\models\LLM` in the engine's folder, as `DownloadKind.StudioTool`.
- Before every run Studio looks whether both files are still there. Gone: the run does not begin, and the page says which model is missing and offers to fetch it.

### Uninstall

- Refused while a run is going on. The dialog names the folder, its parts and their measured size, and what in it is not from Studio ("3 other files, 2.1 GB").
- Only a folder with Studio's own note in it (`studio-engine.json`) is ever deleted. It is renamed first, then deleted for good; what Windows keeps is named.
- Captions, datasets and the models in the user's own folders stay. So do Git, Python and the Visual C++ runtime: other programs may use them.

## The engine as a process

- `python main.py --listen 127.0.0.1 --port <free> --disable-auto-launch --input-directory <Studio's>`. The port is a free one and never 8188, which is the user's own ComfyUI. Ready means: `/system_stats` answers, within 120 s.
- One card: with several, the one with the most memory (`CUDA_VISIBLE_DEVICES`, in `nvidia-smi`'s order).
- **It cannot outlive Studio:** the process is in a Windows job object that ends it with its owner, also when Studio crashes. The same holds for all that the installation starts.
- It stops 10 minutes after the last work, on "Stop", and when Studio closes. It starts again by itself when needed, about 20 s.
- It ends by itself during a run: Studio starts it once more and goes on with the same picture. A second time ends the run.
- The rules of the old app's `ManagedComfyUiEngine` are the pattern (one lock for start and stop, a stop during a start, an exit nobody asked for). The class is not copied.

## Writing the captions

- **One picture is one job** over ComfyUI's HTTP interface (`/prompt`, then `/history/{id}`). The workflow is a file in Studio: `LoadImage`, `SimpleQwenVLggufV2`, `PreviewAny`. `PreviewAny` is part of ComfyUI, so one node pack is enough.
- **The engine sees a small copy** (longer side 1,280 px, turned as the picture says it should be), written into the engine's input folder in Studio's data folder and deleted after the job. The folder is emptied at every start. The dataset's own files are only read.
- The model stays loaded between two pictures (`keep_vram`). After the last one, after "Stop" and after a failure it is unloaded with the pack's `SimpleQwenUnload`, so the card is free again. Another seed per job, or ComfyUI answers from its cache.
- "At most … words" is added to the instruction; the answer is limited to 1,024 tokens. Then the old app's rules: words to leave out are removed as whole words in any case, the trigger word comes first.
- **The node reports its errors as a text** ("❌ Inference failed: …", "[ERROR] …"). Such a text is a failure, never a caption. So is an empty one.
- **Saving:** at once, through `DatasetEditor.SaveCaptionAsync`, never into the file directly.
- **What the user typed wins.** A picture whose caption changed since the run began is skipped and counted. The box with the cursor in it is the user's: its picture goes to the end of the run, and is skipped if the cursor is still there.
  While a picture is being written its box is read-only. A new text is one Undo step in the open page (`DatasetPictureItem.TakeCaption`).
- Two pictures that share a caption file (`x.png`, `x.jpg`) are one caption: the first is described, and the number on the button counts it once.
- **Stop** interrupts the picture being written (`/interrupt`, with the pack's `streaming_mode`) and keeps all that is saved.
- **A picture that does not work** is counted and the run goes on; the picture has the sentence and "Try again". No answer for 5 minutes counts as such, and the engine is started anew. Three in a row end the run: then it is not the pictures.
- **"Take them all back"** puts back the text from before, for each caption that is still the one that was written. One the user changed since is left and counted. It is offered until the next run or until Studio closes.
- A version that is deleted, renamed or no longer readable ends the run with a sentence.

### The card is nearly full

- Before a run Studio compares what is free with what is needed (the size of the two files and 2 GB). Too little: the dialog says so, with the programs that hold the most, and asks. "Write anyway" holds until Studio closes.
- `nvidia-smi` names the free memory, but on Windows not how much each program holds ("[N/A]", tried on 2026-12-27). That comes from Windows' own counters (`GPU Process Memory`, `Dedicated Usage`). Their sum can be more than the
  card has, so the dialog says "about" and shows no line for "the rest".
- When neither answers, the run begins without a question, and the log says that nobody knows.

## SFW mode

- A run belongs to the version it was started in. Switching to SFW mode does not stop it. The page of an NSFW version is hidden as today, and nothing outside that page names it.
- The caption of an NSFW version is as hidden as its pictures.
- "Try it on this one" and the bar are on the page of the version and nowhere else.

## The log

The rules are those of `CLAUDE.md`, "The log (Unified Console)": fixed words and numbers in the message, all from outside in the detail. **Every line below is part of the feature, not an extra:** a task of the plan is not
done without its lines and their test.

| Source | Level | Message (example) | Detail |
|---|---|---|---|
| `EngineInstaller` | Info | `Installing the engine: started` | the folder, the catalog's version |
| | Info | `Checking this PC: started` / `… done in 2.4 s (the graphics card has 32 GB, 105 GB of the disk are free)` | card, driver |
| | Info | the same pair for each of the seven steps | addresses, versions, folders |
| | Debug | `The installer wrote 214 lines` | the lines |
| | Info | `Installing the engine: done in 5 min 14 s (14.3 GB)` | the folder |
| | Info | `Installing the engine: stopped after 1 min 2 s (at step 4 of 7)` | the folder |
| | Error | `Installing the engine: failed after 1 min 17 s (at step 4 of 7)` | the reason, the last 50 lines |
| | Info | `Uninstalling the engine: done in 8.4 s (14.3 GB)` | the folder |
| `EngineProcess` | Info | `Starting the engine: started` / `… done in 19 s` | folder, address, process number |
| | Error | `Starting the engine: failed after 2 min 0 s (it did not answer)` | the last 50 lines |
| | Warning | `The engine ended by itself; it is started again` | exit code, the last 50 lines |
| | Info | `The engine was stopped (by the user)`, `(nothing to do for 10 minutes)` | process number |
| | Debug | `The engine wrote 32 lines` | the lines |
| `CaptionWriter` | Info | `Writing 14 captions: started` | dataset, version, style, instruction, trigger word, words left out |
| | Debug | `Caption 3 of 14: done in 4.0 s (38 words)` | file, text |
| | Warning | `The graphics card is nearly full (3 GB free, about 11 GB needed)` | the programs |
| | Warning | `2 pictures got no caption` (one line per run) | files and reasons |
| | Info | `Writing 14 captions: done in 56 s (12 written, 1 without a text, 1 skipped because the user typed one)` | what was skipped |
| | Info | `The graphics card has its memory back (9.8 GB)` | |
| | Error | `Writing 14 captions: failed after 20 s (3 pictures in a row did not work)` | the last reason |
| | Info | `14 captions taken back` | the files |

- **What the installer and the engine print** is collected and written as one Debug line every 2 s at most, so it cannot push other lines out. Terminal colour codes are taken off first.
- **The SDK marks every line of an error stream as a warning** (git's progress is one). None of it becomes a warning of Studio's.
- One failure is one error. "Show in the Console" opens the drawer with the errors.

## The parts

| Where | What |
|---|---|
| `src/DiffusionNexus.Studio.Engine` (new) | The engine: `EngineCheck`, `EngineInstaller`, `EngineProcess`, `ComfyClient`, `GraphicsMemory`, `CaptionModel`, `CaptionWriter`. Behind two interfaces, `IEngine` and `ICaptionWriter`, both one for the whole app |
| `tests/DiffusionNexus.Studio.Engine.Tests` (new) | xUnit |
| `Core/Datasets/CaptionText.cs`, `CaptionStyles.cs` | Trigger word, words to leave out; the seven styles. Pure |
| `Core/Settings` | `engineFolder`; what the caption dialog was left at |
| `Electron/Components/Pages/Engine/` | The page and the two dialogs about the engine |
| `Electron/Components/Pages/Datasets/` | The caption dialog, the bar, the block in the side panel; `CaptionsStep` and `CaptionBox` get "Write" |
| `Electron/Components/Layout/ShellFooter.razor`, `Services/NavItems.cs` | The engine's cell, the entry "Engine" |

- **The SDK gets a container of its own inside the Engine project.** `AddInstallationServices` registers an `HttpClient` without a time limit as a singleton, and that one must not be handed to anything else in Studio.
- **The folder's own note** (`studio-engine.json`) holds what is installed, the step under way and where the model is. The setting only names the folder. A folder that cannot be found (a drive that is off) is said on the page and is not "not installed".
- New packages: `DiffusionNexus.Installer.SDK.Catalog`, and the SDK at 2.8.2. Nothing else.
- With `DIFFUSIONNEXUS_STUDIO_DATA` set, the engine's preset folder, its input folder and the catalog are in that folder.

### The catalog in Studio

- Studio reads the catalog that is on the PC, which the installer and the old app share, or the one it brings along when that is newer. **It downloads none by itself** and says nothing about new ones; that is a page for later.
- Bringing one along: two files under `Assets/Catalog`, refreshed by a script as in the installer (`Update-CatalogSeed.ps1`, `Test-CatalogSeed.ps1`).

## Licences

What Studio ships stays free of copyleft: the engine is not in the setup program. It is downloaded on the user's PC when he asks for it, and it runs as a program of its own. ComfyUI is GPL-3.0, the node pack and the llama.cpp package are MIT,
the model is Apache-2.0. `docs/third-party-licenses.md` gets a section that says so. No exception is needed.

## Before the first real installation

1. **SDK 2.8.2 is published.** Up to 2.8.1 a catalog that came from GitHub is never replaced by a newer built-in one, so Studio's entry would not be found on a PC with the installer on it.
2. **The catalog has an entry for Studio's engine.** A new one, not the existing "Captioning-Qwen-3-VL": the old app uses that one for its own captions, and another node pack in it would break the old app's check.
   ComfyUI, Python 3.12, PyTorch 2.11.0 with CUDA 13.0, Triton and SageAttention (as the base workload has them), the wheel "JamePeng cu130", the one node pack `ComfyUI_Simple_Qwen3-VL-gguf`, and the model with its projector as in "Upscaling-Z-Image-Turbo Vision".
   ComfyUI is not pinned to a version, like in every other entry; the test caption at the end shows whether what came is good.

Building and all automatic tests need neither: they work with a catalog and a ComfyUI made for the test.

## Tests

- **Core:** trigger word and words to leave out as a table; the word all captions begin with.
- **Engine, with a stand-in for the SDK, the process, ComfyUI and `nvidia-smi`:** the steps' order and mapping; a failed wheel or node pack is a failure; what a second attempt removes, for each step that can stop; the check with
  too little memory, no card, no space on either drive; which model size for which card, one that is there, one that is damaged; a folder that is not Studio's is never deleted.
- **Writer:** each rule of "Writing the captions", above all what the user typed: before his turn, with the cursor in the box, during the picture, after it; Stop; three failures in a row; taking back with one caption changed since.
- **The log:** each line of the table is there, its level is right, and no message holds a name (`TestLog`, `NoMessageHolds`).
- **Pages (bunit):** the block for each state, the numbers in the dialog and on the button, no name in the footer.
- **By hand, on the owner's word:** one real installation in a folder of its own, one stopped in the middle and tried again, 14 captions on a copy of a dataset, a full card, and Studio ended in the Task Manager while the engine writes.

## To be proven first

These three rest on reading code, not on a run. The plan proves them with the first real installation, before the pages are finished; if one is wrong, this design changes.

- `/interrupt` ends a picture within a second or so, and `SimpleQwenUnload` frees the memory afterwards.
- The steps after a removed environment run through with what pip has in its cache.
- The job object ends pip and git as well.

## What differs from the clickable sample

- **The text does not appear letter by letter.** The node hands it over when the picture is finished.
- **PyTorch has no "0.7 of 1.8 GB".** pip does not say it when a program runs it. The step shows its size and how long it has been running. The caption model has the full progress, because it comes through Studio's own queue.
- **Loading the model is no line of its own.** It happens inside the first picture; that picture's line says so.
- One add-on instead of two. The folder's name has no space, one thing less for Python's tools to trip over.
- New: "Remove what is there…" after a stopped installation, or gigabytes would lie around without a way to remove them.

## Left to the builder

Class and CSS names beyond those above, how often ComfyUI is asked for its answer, how the job object is set up for the installation, the exact wording of sentences that are not quoted here.
