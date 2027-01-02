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

The catalog has no mark for NSFW, and its texts are the owner's own. So nothing on the two pages is hidden or blurred. The output of an installation follows the rule for a program's output: closed in SFW mode until "Show it". In Studio's log the names and paths are the detail, as everywhere.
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
3. **The catalog stays up to date** (#192).
4. **ComfyUI workloads** (#193): memory size, models through the queue, the shared model folder, custom nodes and workflows.
5. **"Workloads…" on a ComfyUI's card** (#194): the old app's table for one that is there: what is installed, what is missing, ticks, "Install", "Repair". Its version and its PyTorch stay as they are; a workload that needs a newer one says so before.
6. **Only the models** (#195) of a workload, into the model folder.

The first installation of each real program is a hand test and needs the owner's word; the automatic tests use made-up programs.

## Settled by "like in the old app"

1. **Graphics memory:** Studio marks the size that fits the card, and the user can take another one.
2. **Models go into the shared folder** when there is one.
3. **The catalog:** a new list is offered, and a tick "Always take the new list" does it without asking. The tick is off, as in the old app. This replaces "by itself" in question 3.

## The screens of #192 to #195

**Proposed on 2027-01-02, not yet seen by the owner.** The mock-up is [assets/2027-01-02-install-from-studio/mockup-workloads.html](assets/2027-01-02-install-from-studio/mockup-workloads.html): one file, open it in a browser.
The yellow bar on top is the mock-up's own: the first line picks the issue, the second one of its states. Everything in the app below it can be clicked too, and "Install" plays through what follows.
The PC in it, its folders, speeds and times are made up. The workloads, their files and their sizes are those of the Preview catalog of 29 December 2026 (sizes as their servers gave them on 2 January; a few that did not answer, and those on Civitai, are estimated).

What holds for all four:

- **Nothing changes its size with its state.** The strip with the list, a card, a row of a model, the box at the right and the place of "Install" in it are as high when all is well as when something failed. So nothing moves under the mouse. What may come is a warning that is there from the first moment of a page (no graphics card, an older PyTorch).
- **Everything has a tooltip** that says what it is, in words for somebody who does not know the technology.
- **No button is off without a sentence** right under it that says why, and what to do about it.
- **How much is downloaded, how long that takes at 100 Mbit/s and what is free on which drive** stands beside "Install", before the click.

### The list stays up to date (#192)

A strip between the title of "What do you want to install?" and the programs. It is always there: one that came and went would push the tiles away just when somebody clicks one.

- **At the left** what Studio knows, in two lines: which list is shown, and what a newer one brings by name ("New: MOSS-Image. Changed: Krea-2-Turbo").
- **At the right** the one button that fits ("Take it (2.6 MB)", "Look again", "Try again", "Open Updates"), and the tick "Always take the new list", off.
- It looks when the page is opened, at most once an hour, and never at the start of Studio. The channel is Studio's own.
- What is new or changed has a mark on its tile, as long as the page is open.

| What happens | What the page does |
|---|---|
| It still looks | The list that is there can be used. Nothing is replaced by itself |
| No connection, or nobody answers | It says so, names the day of the list shown, and has "Look again". No warning: nothing is wrong with the PC |
| Taking it fails | The old list stays whole. "Try again" |
| Something is being installed | The new list is offered, and can be taken afterwards, because an installation still reads the old one. With the tick on it is taken then |
| The new list needs a newer Studio | It says so and leads to Updates |
| The tick is on and the user is on the second page already | That page keeps what it shows; the new list is there the next time the first page is opened |

The engine stays on the list Studio brings along. What is installed never changes because a list did.

### A ComfyUI that is ready for something (#193)

**Page 1** gets the group "Workloads: ComfyUI, ready for one thing": tiles with the catalog's own pictures, what it makes, for which cards, and how many of its models are here already. "All / Image / Video / Audio" and "Older ones too" are as decided, and the header's search narrows both groups.
Above them a switch "A new ComfyUI with it / Only its models": the second half is #195. The line below it names the ComfyUIs that are there and leads to their workloads (#194), so that nobody installs a second one because they did not find the way.

**Page 2** is the page #190 has, with three parts more:

- **Graphics memory as a row of buttons**, not the list to fold out that the first mock-up had: each says for how much memory it is and how large all its models are together, and "★ fits" stands at the one for this card. So what the choice costs is seen before it is made. The sentence below says what a larger or a smaller one means.
- **Where the models go**, the two choices as decided. Without a model folder the first one is off, says why, and has "Set one…".
- **The models**, one row each: the file, what it is for in plain words, where it goes. "Already here" has no tick, is not fetched and not counted.

Workflows, custom nodes and the shortcuts are under "More", because nobody has to decide anything there.

**The card** afterwards: it installs, or it waits; then it is "Ready" while its models still arrive, with a thin bar in a place that is always kept free, and it can be started already.
When a model or a custom node did not arrive, the card says which one and why, in orange and not in red, because everything else works. "1 missing…" leads to the page of that workload (#194), where "Install" tries it again. So there is one place for repairing, not two.

| What happens | What the page does |
|---|---|
| The card has less memory than the smallest size | That size is chosen, nothing says "fits", and the sentence says that it may be slow or stop. It is not forbidden |
| No NVIDIA card | The warning and the tick of #190 |
| Every model is here | "Models to download: none", and "Install" fetches the program alone |
| A file of that name is here with another size | It may be half a file or another model. The row says so and has no tick. With the tick the right one is fetched, and the old one goes to the Recycle Bin |
| Too little space on one of the drives | "Install" is off. The sentence has both numbers and what helps: untick a model, less graphics memory, the other drive |
| No connection | "Install" is off, with "Look again". The sizes are not known then, because they are not in the catalog (below) |
| The program itself fails | The card of #190. No model has been asked for yet, so nothing is lost |
| Civitai or Hugging Face want a key | The row says so and leads to Accounts |

### Workloads for a ComfyUI that is there (#194)

**Each ComfyUI's card gets "Workloads…"** at its foot. It opens the old app's table as a page: what is here, all or a part of it, stands on top, the rest below. Each row says in words what is missing ("2 models and 2 custom nodes missing").

**"Partly here" means that something is here that only this workload brings.** In the old app nearly every row says "Partial" as soon as ComfyUI-Manager is there, because many workloads share it. What is here of the others is said as a number ("6 of its 17 parts are here already").

**The page of one workload** is page 2 once more, with the custom nodes and workflows in the open, because here they are what one comes for. What is missing has a tick, what is here has none. The box at the right has "Install", and under it "Repair" with what it does: it installs the Python packages of this workload's custom nodes once more, and deletes nothing.

- **The order:** custom nodes, workflows, then the models through Studio's downloads. ComfyUI can be started again as soon as the custom nodes are in.
- **The work goes on when the page is left.** The card shows the same step and has "Stop". What is finished stays; the custom node that is being installed is taken away again.
- **One at a time,** together with the installations. It waits in the same line.
- **A custom node that failed** is red, keeps its tick and says what went wrong. Studio remembers it, and the next try deletes its folder and fetches it anew. Only a folder that Studio has made itself is ever deleted.
- **A workflow that is there is never written over,** because the user may have changed it.

| What happens | What the page does |
|---|---|
| Everything is here | "Everything of it is here." "Repair" can still be used |
| This ComfyUI runs, and custom nodes are ticked | The button says "Stop ComfyUI and install…" and asks first; a tick, on, starts it again afterwards |
| It runs, and only models or workflows are ticked | It can go on running |
| It was started outside Studio | "Install" is off: it has to be stopped where it was started |
| The workload is made for a newer PyTorch | A warning at the top of the page: see the questions |
| The models go into the shared folder, and this ComfyUI does not know it | It is said at that choice, before the click: see the questions |
| Portable, Desktop, or without a virtual environment | The page says why no workload can be added, and offers a new ComfyUI beside it, or the models alone |

Not in the first version, and said here so that nobody expects it: there is no way back. Studio writes the versions of all Python packages into the run's log before it begins, so that somebody can find out what changed, but it does not put them back. Removing a workload is not part of it either.

### Only the models (#195)

"Only its models" on page 1 shows the same tiles, without the workloads that have no models. A tile leads to a page with the memory, the folder, the models and nothing else. The button says what it does: "Download 3 models". After the click the rows show how far each one is, and Downloads has them as it has every other file. There is no card and no run in the history, because nothing was installed.

- **"Where they go"** has the model folders of the settings and "Another folder…", for this download only. In it each model goes where ComfyUI looks for it.
- **Here already** is what lies in one of the model folders, by name and size. It has no tick.

| What happens | What the page does |
|---|---|
| Everything is here | "All its models are here. Nothing has to be downloaded." |
| No model folder is set | "Choose a folder…" stands right there. The chosen one becomes the model folder in the settings, and the page says so |
| Too little space, no connection | As in #193 |
| A download failed | Its row says why, and "Download 1 model" fetches it again; so does "Try again" in Downloads |

### What was found while this was designed

Read in the Installer SDK on 2027-01-02, none of it tried:

- **Nothing holds PyTorch today.** The SDK installs a custom node's packages with a plain `pip install -r requirements.txt`, and a custom node that names another torch replaces it. "PyTorch stays as it is" needs a file of constraints with the installed versions of torch, torchvision and torchaudio for every such call. That belongs into the SDK, and it is the first thing to do for #194. A custom node that cannot live with it then fails, and is named.
- **The sizes of the files are not in the catalog.** They are asked from the server of each file. Without a connection they are not known, so they should be kept with the list once they were asked for. Better would be a field in the catalog.
- **The SDK writes `extra_model_paths.yaml` whole,** with a copy of the old one. For a ComfyUI that is there Studio has to add its part and leave the rest.
- **It skips every custom node whose folder is there,** as said above. So Studio's own note of what failed is needed.
- **A workload names the PyTorch it was made with,** not the oldest one it runs with, and no version of ComfyUI at all. So Studio can only say "made for a newer one", never "does not run".

### Questions for the owner

1. **May Studio tell a ComfyUI that is there about your model folder?** Without that it does not see the models Studio fetches for it. It means a change of its file `extra_model_paths.yaml`; what is in there stays, and a copy of the old file is kept. The other way is that the models go into this ComfyUI's own folder, and then lie on the disk twice as soon as a second one needs them.
   **Recommended: yes.** The page says so before the click, and the other choice is right below it.
2. **A workload that was made for a newer PyTorch than a ComfyUI has: allow it, or refuse it?** Many run all the same, and nobody can know it before. To refuse is safe, but forbids what would work.
   **Recommended: allow it with a tick,** and offer a new ComfyUI for it beside it. That one takes about 9.5 GB, because the models are shared.

## As built

### Install a program (#190)

- **The pages** are those of the mock-up, without the group of workloads, which comes with #193. The header's search does not narrow the six tiles.
- **The folder** is the installation's own, and the program lies one folder below it (`{folder}\{repository}`): the SDK puts AI-Toolkit's Python and start scripts beside the repository. The page says where it goes.
- **Three states more on a card** than the mock-up had: one that waits for another installation, one whose files are being deleted, and one that another Studio is installing. That one has no "Stop".
- **"Remove what is there…" stands on the card**, where "Stop" was, and not behind "⋮": nothing that matters is hidden behind a click.
- **AI-Toolkit's "For training"** is ticked only when there is none yet. Without the tick the one that trains now stays that, also when it never had a mark.
- The SDK's own step for AI-Toolkit's page starts npm past Studio's process runner, so "Stop" could not end it. Studio has its own step for it. To be said at the SDK.
- **Two states and one entry came with the first review:** "Checking" while Studio looks at what is there, "Not in the list" for a finished one that could not be saved, and "Take it off the list, keep the files…" in the menu of an unfinished one.
- **What speaks against deleting** is said as "1 thing in it may be yours": something newer than the installation, a folder that has changed since, or a model or a picture where users put theirs.
- Known limits: the free space on the second page does not take off what waiting installations will need: on a drive that gets full, a step fails and says so. After "Stop" a setup program of Windows runs to its end, and the next installation in the line may begin before that.
  After a restart of Studio, finished programs stand in the order of the list, below the unfinished ones.
- Not tried: a real installation of any of the six. That is the owner's.
