# The engine, and captions for datasets: design

Date: 2026-12-27. Status: approved by the owner on 2026-12-27. One issue, one PR. Plan: `docs/superpowers/plans/2026-12-27-engine-captions.md`.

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
- Taking over the old app's engine, or any ComfyUI the user installed themselves (owner: Studio has its own engine).
- A "Catalog" page in the settings. It comes with the Installer Manager.
- AMD and Intel cards, and writing captions on the processor.

## Anti-goals

- "Installed" on the screen for an engine that has not written one caption yet.
- An engine, or a pip or git of its installation, that goes on running after Studio is closed.
- A dataset's or a file's name in the footer, on the Engine page, or in the message of a log line.
- Touching a folder, a Python, a model, a ComfyUI or a catalog that is not Studio's.

## Approaches

| | What it is | Trade-off |
|---|---|---|
| **A. The Installer SDK and an entry in the catalog** (chosen) | The SDK's installation, which the installer uses too. What belongs into the engine is an entry in the catalog | The owner maintains it in the Catalog Editor like every other workload. Needs a catalog release before Studio's release |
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
| The card cannot do it | "Not possible on this PC", the reason, and that typing works as before |

Each picture's caption box gets "Write" (or "Write again" when there is a text). It writes this one caption with the settings the dialog was left at.
The viewer uses the same box and does not get the button.

### Set up the engine (dialog)

- **Will it work:** the card and its memory, or what is in the way ("Which cards" below). Then there is no "Install".
- **What is installed, with its size:** ComfyUI, Python and PyTorch; the caption model. When the model is on this PC already: "nothing to download", and where it is.
- **What else happens on this PC**, only when it applies: Git or Microsoft's Visual C++ runtime is missing and gets installed; Windows may ask for permission for each of the two.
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

- A bar above the captions: "Writing 3 of 14 · about 44 s left" and "Stop", which says "Stopping…" until the engine has let go. The time left comes from the pictures of this run and appears after the second one.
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

Seven steps for the user. Steps 2 to 5 are one call of the SDK (`IInstallationOrchestrator.InstallAsync`, as in the installer); its own steps are mapped to these.

| Step | What happens |
|---|---|
| 1 This PC is checked | Card, memory, driver, space, Git, Visual C++ runtime. Studio asks these itself (`nvidia-smi`, `IVcRuntimeDetectionService`, `IGitService`), so the SDK has no question left to ask in the middle |
| 2 ComfyUI | `GitSetup`, `CloneMainRepository` |
| 3 Python | `PythonCheck`, `CreateVirtualEnvironment`, `VcRuntimeSetup` |
| 4 PyTorch | `InstallTorch`, `InstallTriton`, `InstallSageAttention` |
| 5 The parts that write captions | `InstallRequirements`, `InstallLlamaCpp`, `CloneAdditionalRepositories`, `PostInstall`. Then the engine starts for the first time and has to know the nodes Studio uses (see below) |
| 6 Caption model | Studio's download queue, never the SDK: so it can be paused, goes on after a restart, and is in the Downloads list |
| 7 A test caption | The engine describes a small picture that comes with Studio. Only a text with words in it makes the engine "installed" |

- The SDK runs its steps in its own order (Git, Python, ComfyUI, environment, …). Studio shows a step as done when all its parts are, and as the current one the first that is not.
- **The SDK's "success" is not enough.** It goes on after a failed llama.cpp wheel and reports success, and it calls a node pack installed before the pack's own packages are. So step 5 ends with a proof, before the
  large model is downloaded: the engine starts, and `/object_info/{node}` answers for the four nodes Studio uses (`LoadImage`, `SimpleQwenVLggufV2`, `PreviewAny`, `SimpleQwenUnload`). If not, step 5 has failed; the reason is what the engine printed.
  The pack loads llama.cpp only when it writes, so knowing its nodes says nothing about the wheel: a failed row for the wheel or for the pack in the SDK's own report is a failure of step 5 as well.
- **Triton, SageAttention and the Visual C++ runtime** are no reason to stop, as for the SDK: captions do not use the first two, and the test caption shows whether the third is missed. Each that failed is a warning in the log.
- **Options:** every model and workflow of the entry excluded, no shortcuts, no `extra_model_paths.yaml`, the wheel's address resolved from the catalog by the entry's `selectedLamaCppWheelId`.
  `RunPreChecksAsync` is not called: on a second attempt it finds ComfyUI's folder and asks whether to switch to another kind of installation.
- **"Try again" never builds on something half finished.** The SDK takes a folder that is there for a finished one: an interrupted clone counts as cloned, a node pack without its packages as installed.
  So Studio notes the step under way in the engine's folder, and what "Try again" does depends on it:

| It ended in | "Try again" |
|---|---|
| Step 1 | Begins there |
| Steps 2 to 5 | Removes the Python environment and the node packs, and ComfyUI's folder too when step 2 did not end. Then steps 2 to 5 again. What pip has loaded completely comes from its cache; a half-loaded PyTorch starts again |
| Step 6 | Goes on with the download where it was. Nothing is installed again |
| Step 7 | Only the test caption. The second time in a row it goes back to step 2 and leaves the model as it is |

- **Stop** ends the running step with its processes; in step 6 it pauses the download. What is there stays for "Try again", until "Remove what is there…".
- **Studio closed in the middle:** pip and git end with it, and the next start says "The installation stopped". The exception is step 6: the download goes on at the next start, as every download does, and step 7 follows it.
- The installers of Git and of the Visual C++ runtime are Windows' business: they run with other rights, and nothing of Studio's ends them in the middle.

### Which cards

The entry installs PyTorch for CUDA 13.0, and that decides:

| Asked of `nvidia-smi` | Needed | Otherwise the dialog says |
|---|---|---|
| Is there one | an NVIDIA card | which card this PC has, and that it takes one from NVIDIA |
| `compute_cap` | 7.5 or more (RTX 20 and GTX 16 series, and all newer ones) | that this card is too old for it |
| `memory.total` | 8 GB | how much it has |
| `driver_version` | 580 or newer | that the driver has to be updated first, and which one is there |

- **7.5** is what the files hold: PyTorch 2.11.0 and the llama.cpp package, both for CUDA 13.0 on Windows, have code for 7.5 and newer and none for older cards (looked at on 2026-12-27).
- **580** is NVIDIA's number for CUDA 13.x ([minor version compatibility](https://docs.nvidia.com/deploy/cuda-compatibility/620/minor-version-compatibility.html)). NVIDIA gives no separate one for Windows.
- When `nvidia-smi` does not answer but Windows knows an NVIDIA card, the driver is missing, and the dialog says that.
- A test compares this table with the CUDA version of the entry that comes with Studio: when that one changes, the test fails and somebody looks.

### The caption model

- Qwen3-VL-8B-Abliterated-Caption-it (Apache-2.0) in four sizes, by the memory of the card. The links are the catalog entry's: of the model and of the projector the one for the largest memory that is not more
  than the card's. Size and hash come from Hugging Face (`IHuggingFaceOffers.FindAsync`).

| Card | Model | Projector | Together |
|---|---|---|---|
| 8 GB | Q4_K_M | Q8_0 | 5.4 GB |
| 12 GB | Q5_K_M | f16 | 6.5 GB |
| 16 GB | Q6_K | f16 | 7.3 GB |
| 24 GB and more | Q8_0 | f16 | 9.2 GB |

- **Studio looks first in the model folders of the settings** (those that are switched on, with their subfolders), by the names of these files. Any of the sizes that fits the card is used from where it is, with a projector
  beside it; a missing one of the two is downloaded. A file counts when its size is the one Hugging Face names; when Hugging Face cannot be asked, the name is enough.
- What is downloaded goes to `ComfyUI\models\LLM` in the engine's folder, as `DownloadKind.StudioTool`. The engine makes that request itself, as the Gallery's tagger does (`IHuggingFaceOffers.RequestAsync` takes the user's kinds of models only).
- Before every run Studio looks whether both files are still there. Gone: the run does not begin, and the page says which model is missing and offers to fetch it.

### Uninstall

- Refused while a run is going on. Downloads into the folder are paused first and leave the list once Windows has let the folder go: when it refuses, nothing is lost. The dialog names the folder, its parts and their measured size, and what in it is not from Studio ("3 other files, 2.1 GB").
- Only a folder with Studio's own note in it (`studio-engine.json`) is ever deleted. It is renamed first, then deleted for good; what Windows keeps is named.
- The SDK adds ComfyUI's folder to `safe.directory` in the user's Git settings. That one line is taken out again.
- Captions, datasets and the models in the user's own folders stay. So do Git, Python and the Visual C++ runtime: other programs may use them.

## The engine as a process

- `python main.py --listen 127.0.0.1 --port <free> --disable-auto-launch --input-directory <Studio's>`. The port is a free one and never 8188, which is the user's own ComfyUI. Ready means: `/system_stats` answers, within 120 s.
- One card: with several, the one with the most memory (`CUDA_VISIBLE_DEVICES`, in `nvidia-smi`'s order).
- **It cannot outlive Studio:** the process is in a Windows job object that ends it with its owner, also when Studio crashes. The same holds for the pip and git of an installation.
- It stops 10 minutes after the last work, on "Stop", and when Studio closes. It starts again by itself when needed, about 20 s.
- It ends by itself during a run: Studio starts it once more and goes on with the same picture. A second time ends the run.
- The rules of the old app's `ManagedComfyUiEngine` are the pattern (one lock for start and stop, a stop during a start, an exit nobody asked for). The class is not copied.

## Writing the captions

- **One picture is one job** over ComfyUI's HTTP interface (`/prompt`, then `/history/{id}`). The workflow is a file in Studio: `LoadImage`, `SimpleQwenVLggufV2`, `PreviewAny`. `PreviewAny` is part of ComfyUI, so one node pack is enough.
- **The engine sees a small copy** (longer side 1,280 px, turned as the picture says it should be), written into the engine's input folder in Studio's data folder and deleted after the job. The folder is emptied at every start. The dataset's own files are only read.
- The model stays loaded between two pictures (`keep_vram`). After the last one, after "Stop" and after a failure it is unloaded with the pack's `SimpleQwenUnload`, so the card is free again. Another seed per job, or ComfyUI answers from its cache.
- The model works with room for 4,096 tokens: at most 1,600 for the picture, 1,024 for the answer, the rest for the instruction, whose box takes 4,000 characters. The old app reserves twice as much; the smaller room is what lets a card with 8 GB do it.
- "At most … words" is added to the instruction. After that the old app's rules: words to leave out are removed as whole words in any case, the trigger word comes first.
- **The node reports its errors as a text** ("❌ Inference failed: …", "[ERROR] …"). Such a text is a failure, never a caption. So is an empty one.
- **Saving:** at once, and only when the file still holds the text that was there when the run began. `DatasetEditor` gets a second way to save for that, `SaveCaptionIfStillAsync`: it compares and writes under the
  editor's lock, and otherwise writes nothing and says so. Today's `SaveCaptionAsync` is made for the person at the keyboard: it always writes, and only hands back what it replaced. "Take them all back" saves the same way.
- **What the user typed wins.** A picture whose caption changed since the run began is skipped and counted. The box with the cursor in it is the user's, in the Captions step and in the viewer: its picture goes to the end of the run, and is skipped if the cursor is still there. `CaptionBox` tells of the cursor for that; today nobody knows of it.
  While a picture is being written its box is read-only. A new text is one Undo step in the open page (`DatasetPictureItem.TakeCaption`).
- Two pictures that share a caption file (`x.png`, `x.jpg`) are one caption: the first is described, and the number on the button counts it once.
- **Stop** interrupts the picture being written (`/interrupt`, with the pack's `streaming_mode`) and keeps all that is saved. The pack listens only while it writes the text, not while it loads the model or looks at the picture.
  When it has not let go after 10 s, Studio ends the engine; it starts again when needed.
- **A picture that does not work** is counted and the run goes on; the picture has the sentence and "Try again". No answer for 5 minutes counts as such, and the engine is started anew. Three in a row end the run: then it is not the pictures.
- **"Take them all back"** puts back the text from before, for each caption that is still the one that was written. One the user changed since is left and counted. It is offered until the next run or until Studio closes.
- A version that is deleted, renamed or no longer readable ends the run with a sentence.

### The card is nearly full

- Before a run Studio compares what is free with what is needed (the size of the two files and 1.5 GB, less what the engine itself holds already: 6.9 GB for the smallest size, 10.7 GB for the largest). Too little: the dialog says so, with the programs that hold the most, and asks. "Write anyway" holds until Studio closes.
- `nvidia-smi` names the free memory, but on Windows not how much each program holds ("[N/A]", tried on 2026-12-27). That comes from Windows' own counters (`GPU Process Memory`, `Dedicated Usage`). Their sum can be more than the
  card has, so the dialog says "about" and shows no line for "the rest".
- The installation's test caption is tried on a full card too, or a card that is always this full would never get an engine. The step says that it can take minutes. When it fails there, the page names the memory as the reason, and it does not count as one of the two failures after which the parts are installed anew. An engine that does not start keeps its own reason and counts, also on a full card.
- When neither answers, the run begins without a question, and the log says that nobody knows. The 1.5 GB were reckoned; the first real run measured 1.3 GB (2026-12-28).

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
| | Warning | `Triton could not be installed; captions do not need it` | the reason |
| | Info | `This PC cannot run the engine (the card has 6 GB, 8 GB are needed)` | card, driver |
| | Info | `Uninstalling the engine: done in 8.4 s (14.3 GB)` | the folder |
| | Warning | `The graphics card does not answer.` (once, for an engine that is installed) | what to do about it |
| `EngineProcess` | Info | `Starting the engine: started` / `… done in 19 s` | folder, address, process number |
| | Error | `Starting the engine: failed after 2 min 0 s (it did not answer)` | the last 50 lines |
| | Warning | `The engine ended by itself` | exit code, the last 50 lines |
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
| `Core/Datasets/DatasetCaptions.cs`, `DatasetEditor.cs` | Saving a caption only when it is still the expected one |
| `Core/Settings` | `engineFolder`; what the caption dialog was left at |
| `Electron/Components/Pages/Engine/` | The page and the two dialogs about the engine |
| `Electron/Components/Pages/Datasets/` | The caption dialog, the bar, the block in the side panel; `CaptionsStep` and `CaptionBox` get "Write" |
| `Electron/Components/Layout/ShellFooter.razor`, `Services/NavItems.cs` | The engine's cell, the entry "Engine" |

- **The SDK gets a container of its own inside the Engine project.** `AddInstallationServices` registers an `HttpClient` without a time limit as a singleton, and that one must not be handed to anything else in Studio.
- **The folder's own note** (`studio-engine.json`) holds what is installed, the step under way and where the model is. The setting only names the folder. A folder that cannot be found (a drive that is off) is said on the page and is not "not installed".
- New package: `DiffusionNexus.Installer.SDK.Catalog` 2.8.1. `DiffusionNexus.Installer.SDK.Services`, which Studio has at 2.8.0, goes to 2.8.1 with it. Nothing else.
- With `DIFFUSIONNEXUS_STUDIO_DATA` set, the engine's preset folder, its input folder and the catalog are in that folder.

### The catalog in Studio

- **Studio reads only the catalog it brings along,** unpacked into its own data folder (`CatalogOptions.InstalledCatalogPath`, which switches the shared folders off). The folder there is named after the catalog's number and commit, and the ones of earlier Studios are deleted:
  the SDK unpacks over an older one only when the number is higher, and a catalog that was taken back to a lower number would never arrive.
- Why not the one the installer and the old app share: just reading it can change it. A newer built-in catalog is unpacked into the shared folder, so opening Studio could change what the other two show. It also depends on their
  channel. When Studio gets its catalog page, it changes to the shared one, with the owner's rules for that. Until then a correction of the entry reaches the user with the next Studio.
- For a try before a release `DIFFUSIONNEXUS_CATALOG_PATH` names a checkout of the catalog, as in the installer.
- Bringing one along: two files under `Assets/Catalog`, refreshed by a script as in the installer (`Update-CatalogSeed.ps1`, `Test-CatalogSeed.ps1`).

## Licences

What Studio ships stays free of copyleft: the engine is not in the setup program. It is downloaded on the user's PC when they ask for it, and it runs as a program of its own. ComfyUI is GPL-3.0, the node pack and the llama.cpp package are MIT,
the model is Apache-2.0. `docs/third-party-licenses.md` gets a section that says so. No exception is needed.

## The entry in the catalog

- **A new entry,** not the existing "Captioning-Qwen-3-VL": the old app uses that one for its own captions, and another node pack in it would break the old app's check. Its id is fixed here, so Studio's code can name it: `450db240-24f8-4372-a16f-03a624c49b19`.
- In it: ComfyUI, Python 3.12, PyTorch 2.11.0 with CUDA 13.0, Triton and SageAttention (as the base workload has them), the wheel "JamePeng cu130" (0.4.10: the version the node pack asks for since its V4.0 of 2026-12-22; with the older 0.4.2 the first real installation failed at step 5), the one node pack `ComfyUI_Simple_Qwen3-VL-gguf`, and the model with its projector as in "Upscaling-Z-Image-Turbo Vision".
- ComfyUI is not pinned to a version, like in every other entry. The proof at the end of step 5 and the test caption show whether what came is good.
- **When:** building, the automatic tests and the first real installation work with a checkout that has the entry. Studio's release needs the catalog's release first, because that is what is packed into Studio.

## Tests

- **Core:** trigger word and words to leave out as a table; the word all captions begin with.
- **Engine, with a stand-in for the SDK, the process, ComfyUI and `nvidia-smi`:** the steps' order and mapping; a node that is missing is a failure of step 5; what "Try again" does for each row of its table; Studio closed in each step; the check with
  each row of "Which cards", no space on either drive; which model size for which card, one that is there, one that is damaged; a folder that is not Studio's is never deleted.
- **Writer:** each rule of "Writing the captions", above all what the user typed: before the picture's turn, with the cursor in the box, during the picture, after it, a caption the user emptied, and a save by the user in the same moment; Stop, also one the engine does not hear; three failures in a row; taking back with one caption changed since.
- **The log:** each line of the table is there, its level is right, and no message holds a name (`TestLog`, `NoMessageHolds`).
- **Pages (bunit):** the block for each state, the numbers in the dialog and on the button, no name in the footer.
- **By hand, on the owner's word:** one real installation in a folder of its own, one stopped in the middle and tried again, 14 captions on a copy of a dataset, a full card, and Studio ended in the Task Manager while the engine writes.

## To be proven first

These four rest on reading code, not on a run. The plan proves them with the first real installation, before the pages are finished; if one is wrong, this design changes.

- `/interrupt` ends a picture that is being written, and `SimpleQwenUnload` frees the memory afterwards.
- A card with 8 GB is enough with room for 4,096 tokens (measured as memory used on a larger card, with the smallest size).
- The steps after a removed environment run through with what pip has in its cache.
- The job object ends pip and git as well.

## What differs from the clickable sample

- **The text does not appear letter by letter.** The node hands it over when the picture is finished.
- **PyTorch has no "0.7 of 1.8 GB".** pip does not say it when a program runs it. The step shows its size and how long it has been running. The caption model has the full progress, because it comes through Studio's own queue.
- **Loading the model is no line of its own.** It happens inside the first picture; that picture's line says so.
- One add-on instead of two. The folder's name has no space, one thing less for Python's tools to trip over.
- New: "Remove what is there…" after a stopped installation, or gigabytes would lie around without a way to remove them.
- Older cards and drivers are turned away, not only cards with little memory. The sample knows only "no NVIDIA card".

## Later: another vision model (#144)

The engine's model can be replaced since #144: by two GGUF files of the user's, or by the one of the catalog again. The plan `2026-12-31-engine-vision-model.md` has the decisions; "The engine" in
`CLAUDE.md` has the rules. What this document says about "the caption model" holds for whichever the engine has.

## Left to the builder

Class and CSS names beyond those above, how often ComfyUI is asked for its answer, how the job object is set up for the installation, the exact wording of sentences that are not quoted here.
