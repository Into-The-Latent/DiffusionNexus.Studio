# Installing applications from Studio

Issue #171, milestone "Install applications from Studio". **Approved by the owner on 2027-01-02 on a condition:** "this should be handled basically like in the old app, but … we have to look under the hood if the implementation is good." What that look found is the next section.
The mock-up is [assets/2027-01-02-install-from-studio/mockup.html](assets/2027-01-02-install-from-studio/mockup.html): one file, open it in a browser and click through it. Its sizes, speeds and times are made up.

## The old app, under the hood

Looked at on 2027-01-02 (`DiffusionNexus`, `develop`, 00696e2a).

- **It installs no program.** "New Installation" says "Coming Soon" (`InstallerManagerViewModel.StartNewInstallationAsync`). The Easy Workload Installer does that, with the SDK that Studio uses too.
- **It installs workloads into a ComfyUI that is there:** a table of what is installed and what is missing, with ticks, "Install Selected", "Skip" for one download, and "Repair Dependencies" (`WorkloadInstallService`, 1,267 lines of its own beside the SDK).

**What Studio keeps of it:** that table; "Full", "Partial" and "None" for each workload; models are looked for in every model folder the ComfyUI knows; the memory size that fits the card is marked; downloads go into the shared model folder when its `extra_model_paths.yaml` names one.

**What Studio does not copy,** because the code is not good enough:

| What it does | What comes of it |
|---|---|
| A custom node whose packages failed to install is reported as "Installed" | It does not load in ComfyUI, and nobody is told |
| A node counts as installed when its folder is there | One that was cut off is never installed again |
| There is no "Stop": the call gets a token nobody can cancel | Only closing the app ends it, in the middle |
| The window can be closed meanwhile, and the work goes on unseen | Nobody knows whether it still works |
| "Installation complete" in green, also when parts failed | The failure stands only in the small text |
| No look at the space on the drive, and none whether ComfyUI runs | It ends in the middle, or changes packages under a program that uses them |
| Downloads of its own | No pause, nothing goes on after a restart |

The SDK's own way for an existing ComfyUI (`ExtendExistingInstallationFlow`, since 2.7) does most of this right and has tests. **One fault is in both:** it skips a node whose folder is there, also when its packages failed the last time. Studio therefore remembers which nodes did not come to their end, and removes those folders before the next try (issue 5).

## Why

The owner on 2027-01-01: "note as a big milestone the actual installation, to bring over the installation of whatever [the] Diffusion Installer can do. I want to be able to install applications right from Studio."

Today a program has to be installed somewhere else and then added to Studio by its folder. After this, somebody with an empty PC gets from Studio to a running AI-Toolkit or ComfyUI without leaving it.

## Goals

- From "+ New Installation" to a finished card on two pages: choose, then one page of settings that are filled in already.
- Every application the Easy Workload Installer offers, and its ComfyUI workloads with their models, custom nodes and workflows.
- No model is downloaded or stored twice because of Studio.
- What was begun can always be tried again or taken away, and Studio says which of the two it needs.

## Not goals

- Portable ComfyUI, ComfyUI Desktop, and a ComfyUI without a virtual environment. They can be added and started as now, but get no workload.
- Linux and macOS, AMD and Intel cards beyond what the SDK does with them.
- Making or editing workloads. That is the Catalog Editor's.
- Updating programs: that is #169.

## This has failed if

- a program that works is broken or deleted by an installation beside it,
- somebody finds 40 GB of models a second time on the disk,
- somebody does not know whether it still works or hangs.

## The approaches

| | What it means | For | Against |
|---|---|---|---|
| **A. Studio's own pages on the Installer SDK** | As the engine does it: the SDK installs, Studio asks and shows | One look, one list, Studio's own downloads; the SDK does the installing today already | The questions before the start have to be built again |
| B. The Installer's wizard as a package in both apps | `DiffusionNexus.Installer.Core` and its panels are shared | Nothing is built twice | Five pages of a wizard in an app that has none, and each change has to fit both |
| C. Studio opens the Easy Workload Installer | Studio starts it and takes over what it installed | Little work | Two windows, two downloads systems, and not "right from Studio" |

**Recommended: A.** The installing itself is in the SDK, so it exists once in all three. What the Installer knows beside it is taken over with its tests where Studio needs it: which files a memory size needs, what is there already, how much space it takes.

## The seven questions

### 1. The way through it

**Installations** gets "+ New Installation" beside "+ Add Existing".

**Page 1, "What do you want to install?"** Two groups: *Programs* (AI-Toolkit, ComfyUI, Forge, Automatic1111, Fooocus, ACE-Step) and *ComfyUI, ready for…*, which are the catalog's workloads, with "All / Image / Video / Audio" and a tick "Older ones too".
The header's search box narrows both; the page has none of its own. A program that is here already says so ("You have one") and can be installed again.

**Page 2, the settings.** Everything is filled in; who agrees clicks "Install".

- *Name*, and *Folder*: the folder in which the program's own folder is made, with the line "It goes to E:\AI\ComfyUI". It is the one used last. When that is taken, Studio proposes another (`E:\AI\Krea-2-Turbo\ComfyUI`); it never installs into a folder that has something in it.
- *Graphics memory* (only a workload with several sizes): see "Open" below.
- *Models*: each with its size and a tick. "Already here" for what is in one of the model folders; that one is neither downloaded nor counted.
- *Where the models go*: see question 5.
- *More*, closed: workflows, custom nodes, shortcuts (off: Studio starts the program).
- At the right, always in view: how much it downloads, what it needs on which drive and what is free there, what Windows will ask for, and "Install".

**Before the click Studio looks at the PC** and says what it finds on that page, not after it: no NVIDIA card (ComfyUI can be installed for the processor alone, which takes a tick; for the others it is a warning), too little space, a folder that does not work.
What is installed for all of Windows is named there: Git, Node.js (AI-Toolkit) and Microsoft's Visual C++ runtime, each only when it is missing. Windows asks for permission then.

**After the click** the card is in the list at once, in the state "Installing": the step in words, "step 4 of 8" and the time it has taken. "Console" opens the drawer with what the SDK and its programs write, live, as for a program that runs. There is no page of its own for a run: leaving the list stops nothing.
When it is done the card has its "Launch" and says what is still on its way: "3 of 5 models are still downloading".

### 2. Downloads

**Models go through Studio's queue, as the engine's model does.** The SDK gets all of them as left out. So they can be paused, go on after a restart, share the limit of downloads at once and use the Hugging Face key from the settings.

- They are asked for **when the program itself is installed**, not beside it. Until then the folder holds nothing worth keeping, which makes "Try again" simple (question 4).
- Before that Studio looks for each file by name and size in the model folders. The queue then does not fetch what is there already with the same hash.
- They get a download kind of their own (`ProgramModel`): a workload also brings upscalers, LoRAs and image encoders, and each goes exactly where the workload wants it.
- The price: the install history shows the program's run, and says of the models only how many were handed to the downloads.

### 3. The catalog

**Studio keeps the list up to date itself, following its own update channel:** Stable Studio reads the Stable catalog, Preview the Preview one. There is no second setting.

- It asks when "+ New Installation" is opened, at most once an hour, and never at the start. The list that is there is shown meanwhile, and the new one takes its place when nobody has chosen anything yet.
- It uses the folder both other apps use (`%LocalAppData%\ITL-Shared`), as the catalog's own README describes, so three apps do not each keep one. With a data folder of its own (`DIFFUSIONNEXUS_STUDIO_DATA`) it is in there.
- Without a connection, and the first time, it is the catalog Studio brings along.
- **Studio's engine stays on the one it brings along.** It was tried with that one, and its installation must not change because the list did.
- Shown are the workloads meant for the Installer (`workloadTarget: Installer`) that are released.
- Studio becomes the third app that reads the format. The rule "move Stable to a new format only when the apps can read it" then counts for Studio too, and has to go into the catalog's README.

### 4. When something goes wrong, or Studio is closed

**The card stays, and says which step it was and why**, with "Try again" and, under "⋮", "Remove what is there…".

- **"Try again" begins the program anew** and keeps the answers of page 2. Going on in the middle is no option: when a fetch was cut off, the SDK takes the half folder for a complete one and skips it. What pip and uv have loaded is in their own caches, so the second time is shorter.
- So each try first takes away what the last one left. **Studio deletes a folder only when this very installation has made it:** there was nothing at that place before, its identity (Windows' volume and file number) was noted as soon as it was there, and the installation was never finished. It is renamed first, as the engine's is: while a program uses it nothing is deleted.
- **A finished installation is never deleted by Studio.** It may hold the user's models, pictures and trainings. "Remove from the list…" stays what it is.
- **When Studio closes, the installation ends with it**, because its programs are Studio's. The next start shows "Studio was closed while it was installed" with "Try again". Nothing starts by itself: it may be gigabytes, and the user may not want them now.
- Studio asks before its window closes, or before it restarts for an update, while something is being installed. That holds for the engine too.
- A custom node that fails does not stop it. The card then says "Ready, but 1 custom node is missing", with the name and "Try it again".
- **One installation at a time** in the whole app, the engine's included. They share pip's cache and the setup programs of Windows. A second one waits in the list: "Waits for AI-Toolkit".

### 5. Where models go

**Into Studio's model folder, when there is one** (Settings, "Model folders", the one marked for downloads). The new ComfyUI is told about it with its own file for that (`extra_model_paths.yaml`), which the SDK writes. So a second ComfyUI costs its program alone, and it sees the models that are there already.

- The LoRA folder that gets Studio's downloads is named in that file too, so a LoRA from Civitai, or one that was trained here, is in the new ComfyUI without a copy.
- "In this ComfyUI's own folder" is the other choice. It is the proposal when no model folder is set.
- This is ComfyUI's alone. Forge, Automatic1111 and Fooocus read their own folders; their catalog entries bring no models.
- To be tried before it is built: several folders for one kind of model in that file, and a LoRA folder on another drive.

### 6. SFW mode

The catalog has no mark for NSFW, and its texts are the owner's own. So nothing on the two pages is hidden or blurred. The question before a deletion names none of the files that may be the user's, only their number: they may be their own pictures (review round 3). The output of an installation follows the rule for a program's output: closed in SFW mode until "Show it". In Studio's log the names and paths are the detail, as everywhere.
If a workload ever needs the mark, it is a field of the catalog and goes through `ContentRules`.

### 7. The Installer afterwards

**It stays.** It is the small public download for somebody who wants a program and no studio. Both use the same SDK, the same catalog and the same history, so what one installs the other lists. What is new in installing goes into the SDK, and each app gets it with the next version.

## The parts

| Part | Where | What it does |
|---|---|---|
| `IProgramCatalog` | Engine project, beside `EngineSdk` | The list: programs and workloads, their sizes, keeping it up to date |
| `IProgramInstaller` | the same | One run: begin, stop, its steps and lines; on the SDK, with Studio's `ChildProcesses` |
| `IInstallations` | as now | Owns the cards: one that is being installed is one of them, with its state |
| The queue | as now | The models |
| `IInstallHistory` | as now | Each try is a run there |

The Engine project is the only one that installs with the SDK, and stays it. It gets the name `DiffusionNexus.Studio.Installing` only if that is worth the noise; the proposal is no.

What an installation was asked for (the workload, the answers, the folder and its identity) is in Studio's data folder, one file for each, and goes when it is finished.

## The issues, in this order

Each is one PR that can be judged on screen.

1. **Install a program:** the two pages for the ones without models (AI-Toolkit, ComfyUI with its Manager, Forge, Automatic1111, Fooocus, ACE-Step), the card that installs, its output, stop, try again, remove, the history.
2. **Closing Studio asks** while something is installed, the engine included.
3. **The catalog stays up to date.**
4. **ComfyUI workloads:** memory size, models through the queue, the shared model folder, custom nodes and workflows.
5. **"Workloads…" on a ComfyUI's card:** the old app's table for one that is there: what is installed, what is missing, ticks, "Install", "Repair". Its version and its PyTorch stay as they are; a workload that needs a newer one says so before.
6. **Only the models** of a workload, into the model folder.

The first installation of each real program is a hand test and needs the owner's word; the automatic tests use made-up programs.

## Settled by "like in the old app"

1. **Graphics memory:** Studio marks the size that fits the card, and the user can take another one.
2. **Models go into the shared folder** when there is one.
3. **The catalog:** a new list is offered, and a tick "Always take the new list" does it without asking. The tick is off, as in the old app. This replaces "by itself" in question 3.

## As built

### Install a program (#190)

- **The pages** are those of the mock-up, without the group of workloads, which comes with #193. The header's search does not narrow the six tiles.
- **The folder** is the installation's own, and the program lies one folder below it (`{folder}\{repository}`): the SDK puts AI-Toolkit's Python and start scripts beside the repository. The page says where it goes.
- **Three states more on a card** than the mock-up had: one that waits for another installation, one whose files are being deleted, and one that another Studio is installing. That one has no "Stop".
- **"Remove what is there…" stands on the card**, where "Stop" was, and not behind "⋮": nothing that matters is hidden behind a click.
- **AI-Toolkit's "For training"** is ticked only when there is none yet. Without the tick the one that trains now stays that, also when it never had a mark.
- The SDK's own step for AI-Toolkit's page starts npm past Studio's process runner, so "Stop" could not end it. Studio has its own step for it. To be said at the SDK.
- **Two states and one entry came with the first review:** "Checking" while Studio looks at what is there, "Not in the list" for a finished one that could not be saved, and "Take it off the list, keep the files…" in the menu of an unfinished one.
- **What speaks against deleting** is said as "1 thing in it may be yours": something newer than the installation, a folder that has changed since, or a model, a picture, a song or a workflow where users put theirs.
- Known limits: the free space on the second page does not take off what waiting installations will need: on a drive that gets full, a step fails and says so. After "Stop" a setup program of Windows runs to its end, and the next installation in the line may begin before that.
  Something else that is put into the folder while it is being installed, or within the minute after, has no date that tells it apart (a config, for instance): it goes with the rest. A question that comes up after the page was left is not kept: "Try again" asks it anew.
  After a restart of Studio, finished programs stand in the order of the list, below the unfinished ones.
- Not tried: a real installation of any of the six. That is the owner's.
