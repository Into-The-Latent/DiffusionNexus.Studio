# Gallery: add pictures to a dataset (#80) — implementation plan

Issue: Into-The-Latent/DiffusionNexus.Studio #80, milestone "Gallery".
Branch: `feature/80-gallery-add-to-dataset`, from `main` after #79 is merged (it needs #79's delete through the gallery list).
Read first: `CLAUDE.md` (datasets: the import, its dialogs, the NSFW rule for versions, the dataset list; the Gallery; the
selection bar and "Send To…"; the image viewer), the milestone design
`docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`, and the issue.

## What the user gets

- **Add to dataset…** in the Gallery's selection bar, and "Send To… → Dataset" in the viewer for the open picture.
- A dialog asks **where**: an existing dataset or a new one, one of its versions or a new one, and whether to **copy or move**.
- Then the datasets' own import runs: a file whose name the version has already is asked about (Override / Rename / Ignore),
  exactly as when pictures are added on the dataset's page.
- Afterwards the Gallery says what happened ("12 added · 1 ignored") with a button **Open dataset**.

## What is there already (do not build twice)

- **The import:** `Core/Datasets/DatasetImport.cs` (`PlanAsync(version, paths)`, `RunAsync(version, plan, progress)`,
  `ImportPlan`, `ImportClash`, `ImportResult`). The originals are only read.
- **Its dialog:** `Components/Pages/Datasets/AddPicturesDialog.razor` takes `Dataset`, `Version` and `Paths` and does
  everything from there: looks, asks only when a name is taken (`ClashRow`, "For all"), shows progress, reports
  `OnDone((Message, Problem))`. With `Paths` given it never asks for files.
- **Making a dataset or a version:** `NewDatasetDialog.razor` (name, category, type, "Contains NSFW content") and
  `DatasetEditor.CreateAsync` / `AddVersionAsync(dataset, open, copy: null, …)` for an empty version;
  `DatasetEditor.ChangeSettingsAsync(dataset, c => c.SetNsfw(version, true))` marks a version NSFW.
- **The datasets one may see:** `IDatasetList` (`Services/Datasets/DatasetList.cs`) and how `DatasetsPage` applies the content
  mode to datasets and versions. Use the same rule; do not write a second one.
- **Destinations:** `Components/Grid/Destination.cs` has `Destinations.Dataset`; `DestinationMenu`; the viewer's "Send To…"
  (`ViewerLink` gets the destinations, `SendRequested`). The Gallery passes none today.
- **Deleting gallery files (#79):** `IGalleryList.DeleteAsync` moves files to the Recycle Bin, takes them out of the list,
  and their star and mark go with them.

## What the old app does (read-only reference, `E:\Repos\DiffusionNexus`)

"Add Selected To… → Dataset" in `GenerationGalleryViewModel`: read how it copies or moves and what it asks; it has its own
copy code beside the datasets' import. Studio has one import.

## Decisions (all decided; do not reopen)

1. **One new dialog for "where", then the existing dialog for the rest.** `AddToDatasetDialog.razor` (Gallery) asks for the
   dataset, the version and copy or move, makes a new dataset or version when asked, and then hands over to
   `AddPicturesDialog` with the selected files' paths. Nothing of the import or the clash question is written again.
2. **The dialog's controls** (real controls, no clickable words):
   - "Dataset": a dropdown of the datasets the content mode shows, in the list's order, and a last entry "New dataset…";
     choosing it opens `NewDatasetDialog` and comes back with the new one selected. No dataset folder set, or none readable:
     the dialog says so with a button "Open Settings" and offers nothing else.
   - "Version": a dropdown of that dataset's versions the content mode shows, the highest first and preselected, and a last
     entry "New version (empty)". A dataset whose settings cannot be read offers no new version and says why (the editor's
     own sentence).
   - "Copy" / "Move": two radio buttons, Copy first and preselected. Under Move one line: "The originals go to the Recycle
     Bin once they are in the dataset."
   - A summary line with exact numbers: "12 pictures and 3 videos".
   - Confirm "Add"; Cancel. The new version is made only at "Add", not when it is picked in the dropdown.
3. **Content made from NSFW content is NSFW.** A file is NSFW here when the Gallery's verdict says so (a mark or a rating);
   "not checked" is not.
   - When the selection holds an NSFW file and the target version is not NSFW, the dialog says "This version will be marked
     NSFW, because 4 of the files are." and the version is marked before the first file is added.
   - For a new dataset in that case, `NewDatasetDialog` opens with "Contains NSFW content" ticked and fixed (a new optional
     parameter; the datasets page passes nothing and is unchanged).
   - If then none of the NSFW files arrived (all failed or were ignored) and the version was not NSFW before, the mark is
     taken back.
   - SFW mode: an NSFW file is never in the selection, and NSFW datasets and versions are not offered.
4. **"Move" needs to know which files arrived.** `ImportResult` gets `IReadOnlyList<string> Arrived`: the source paths of the
   pictures and videos that are in the version now (added, or replacing another). Ignored, failed and not-yet-reached files
   are not in it. Every existing caller ignores it. After a move's import, exactly the arrived originals go through
   `IGalleryList.DeleteAsync`; one that the Recycle Bin refuses stays in the Gallery and is named. A cancel in the middle
   removes only originals that arrived.
5. **A moved file's star does not move with it** (as in the old app); it goes with the original (#79). Its mark too: the
   dataset has the version's NSFW flag instead.
6. **Captions:** only the pictures and videos are handed over. A `.txt` beside a gallery file is not looked for.
7. **Afterwards**, a note above the Gallery's grid that goes at the next change: the import's own message
   ("12 added · 1 replaced · 2 ignored"), for a move also "11 moved to the Recycle Bin" and what could not be moved, and a
   real button "Open dataset" that goes to the dataset's page with that version open. A problem is said as the dialog
   reports it. The dataset list is refreshed.
8. **The viewer:** the Gallery gives its viewer the one destination `Destinations.Dataset`; "Send To… → Dataset" opens the
   same dialog for the open picture, in the main window (as the viewer's "Delete…" does when undocked). After a move the
   viewer moves on and says "{name} was moved to {dataset}, V{n}."
9. **A blurred picture (#89)** can be added like any shown picture. Only shown files are added: what SFW mode or a filter
   hides at the moment of "Add" is left out, as in #79.

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings, 0 errors), the tests named, commit, push.

### Task 1: the import says what arrived

- Decision 4, first half: `Core/Datasets/DatasetImport.cs` (`ImportResult.Arrived`).
- Tests in the import's existing test class: arrived for new, renamed and overriding files; not for ignored, failed, and for
  files after a cancel; a caption on its own is never in it; every existing test green unchanged.
- Check: `dotnet test tests/DiffusionNexus.Studio.Core.Tests --no-build --filter "FullyQualifiedName~DatasetImport"` green.

### Task 2: the "where" dialog

- Decisions 1 to 3: `Components/Pages/Gallery/AddToDatasetDialog.razor` (new), `NewDatasetDialog.razor` (the optional fixed
  NSFW parameter), `app.css`.
- Tests (bunit, with the real dataset reader and editor on temp folders, as the datasets' tests do): the dropdowns' content in
  SFW and NSFW mode; "New dataset…" and back; "New version (empty)" made only at "Add"; the NSFW sentence and the mark set
  before the first file; the mark taken back when no NSFW file arrived; the fixed tick; no dataset folder; unreadable
  settings; the summary's numbers; the datasets page's own dialogs unchanged.

### Task 3: the Gallery

- Decisions 4 (second half), 5 to 9: `GalleryPage.razor`, `GallerySession.cs` (a method that runs the move's delete for the
  arrived files that are still shown), `GalleryItem.cs` if the viewer needs it, `Destination.cs` only if a text is missing.
- Tests in `GalleryPageTests` / `GallerySessionTests`: the button's on/off; copy leaves the Gallery as it was; move removes
  exactly the arrived files (a clash ignored stays; a failed one stays; a refused Recycle Bin is named); the note's texts with
  exact numbers; "Open dataset" navigates to the version; the viewer's "Send To… → Dataset" and its sentence after a move; a
  file hidden between the selection and "Add" is left out; a blurred file is added.
- Check: all tests of the solution green.

### Task 4: headless check, documents

- The recipe of the issues before (read `…\scratchpad\g79\drive`, else `g89\drive`): the built exe from a copy of the build
  output, `DIFFUSIONNEXUS_STUDIO_DATA` set for that one process to a new scratch folder `…\scratchpad\g80`, generated pictures
  and generated datasets in a scratch dataset folder (set through the scratch settings file), playwright-core. Never
  `dotnet run`, never an Electron window, never the owner's settings, datasets or gallery folders.
- Check and report, numbers against the files on disk:
  - copy 20 selected files (3 of them videos) into an existing version: 20 files there, the Gallery unchanged;
  - into a new dataset and into a new version;
  - a name that is taken: each of the three choices, and "For all";
  - NSFW: in NSFW mode, files with an NSFW rating into a safe version: the sentence, the version marked, the dataset then
    hidden in SFW mode;
  - move: without the Electron shell there is no Recycle Bin, so every original "could not be moved" and stays, with the
    right numbers; say plainly that the real move was exercised only with the fake bin in the tests;
  - the note and "Open dataset".
- Screenshots (generated pictures, SFW mode) into `…\scratchpad\g80\shots`: the dialog, the clash question, the note.
- Documents: `CLAUDE.md` (the Gallery: add to dataset through the datasets' import; `ImportResult.Arrived`; the NSFW rule),
  and in the milestone design an "As built" section for #80 with the old-app table and the known limits.

## Known limits to write down (not to solve)

- A move is a copy followed by the Recycle Bin, so it needs room for both for a moment, and the originals can be found in the
  Recycle Bin.
- The real Recycle Bin is reached only inside the Electron window; no automated check covers it.
- A caption file beside a gallery picture is not taken along.
- "Training run" as a destination and the other "Send to" pages are not in this issue.

## Out of scope

Training runs; other destinations; captions from generation data; rating pictures while adding; any change to the import's
rules or to the clash question; the Image Editor.

## Rules for the builder

- Work only in the worktree of this branch. Commit and push after each task (`gh auth switch --user Into-The-Latent` right
  before every push). No pull request, no merge.
- Never run a check on the owner's settings, library, datasets or gallery folders; never read or write
  `%LocalAppData%\DiffusionNexus.Studio` or `%LocalAppData%\DiffusionNexus`. Never move anything to the real Recycle Bin.
  Stop only processes you started, by process id.
- No new package. FluentAssertions stays 7.2.2.
- A script over about 6,000 characters or with a double backslash goes into a file first. Read a file with the Read tool before
  you Edit or Write it. Never Read a file in the same step as the command that makes it.
- When the plan does not fit the code, stop and report instead of improvising.
