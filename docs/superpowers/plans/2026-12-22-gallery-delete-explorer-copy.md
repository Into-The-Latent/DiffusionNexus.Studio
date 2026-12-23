# Gallery: delete, show in Explorer, copy files (#79) — implementation plan

Issue: Into-The-Latent/DiffusionNexus.Studio #79, milestone "Gallery".
Branch: `feature/79-gallery-delete-explorer-copy`, from `main` once #89 is merged (else on top of #89's branch).
Read first: `CLAUDE.md` (the Gallery, the shared grid and selection bar, the image viewer, datasets' delete, the desktop
shell), the milestone design `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`, and the issue.

## What the user gets

- **Delete…** for the selection (button in the selection bar, key Delete in the grid, "Delete…" and key Delete in the
  viewer): a dialog names how many pictures and videos, and moves them to the Recycle Bin.
- **Show in Explorer** for the selection: one file is selected in its folder; several open each folder once.
- **Ctrl+C** copies the selected files, to paste them in Explorer or another program.

## What is there already (do not build twice)

- **The Recycle Bin:** `IRecycleBin.MoveAsync(path)` (`Core/Datasets/IRecycleBin.cs`), `ElectronRecycleBin` (one item at a
  time; false = not deleted, never a plain delete), `NullRecycleBin` outside Electron (nothing is ever deleted).
- **Datasets delete pictures the same way:** `Components/Pages/Datasets/VersionView.razor` (`StartDelete`, `OnViewerDelete`,
  `DeletedAsync`) and `DeletePicturesDialog.razor`: the dialog, its wording, its busy state, what it says about files that
  could not be deleted, and how the viewer's "Delete…" reaches the page (`IDeletableItem`, `ViewerSession.RequestDelete`,
  `ViewerLink.DeleteRequested`, `IDesktopShell.FocusMainWindowAsync` when the viewer is undocked). Follow it.
- **Explorer:** `IDesktopShell.ShowItemInFolderAsync(path)` and `OpenFolderAsync(path)`; they never throw.
- **The one gallery list owns what changes the files' state** (#77): `IGalleryList.SetFavoritesAsync` writes, replaces
  `Current` under the list's turn and raises `Changed`. Deleting follows that pattern.
- **Marks:** `IGalleryMarks.SetMarkAsync(paths, null)` takes a mark back. **Favorites:** `GalleryFavorites.Set(folder, names, false)`.
- **Text to the clipboard:** `IClipboard.SetTextAsync` (`ElectronClipboard`, `NullClipboard` outside Electron). There is no
  way to put files on the clipboard yet.

## What the old app does (read-only reference, `E:\Repos\DiffusionNexus`, `GenerationGalleryViewModel`)

"X" on a tile and "Delete Selected" delete for good (`File.Delete`) after a question, and drop the tile also when the file
could not be deleted; "Open Folder" opens the folder of one file; Ctrl+C puts the selected files on the clipboard.

## Decisions (all decided; do not reopen)

1. **Deleting goes through the list:** new `IGalleryList.DeleteAsync(IReadOnlyList<string> paths, IProgress<int>? done,
   CancellationToken ct)` → the paths that could not be moved to the Recycle Bin. One file after the other through
   `IRecycleBin`. A cancel stops before the next file; what was moved stays moved. At the end (and at a cancel) the list
   replaces `Current` without the moved files, under its turn, raises `Changed` once, and starts a look nobody waits for.
   It never deletes anything that is not in `Current.Files` at that moment, and never a folder.
2. **What goes with a moved file:** its star (the folder's `.favorites.json`, through `GalleryFavorites.Set(…, false)`) and
   its NSFW mark (`IGalleryMarks.SetMarkAsync(…, null)`), so a later file of the same name starts clean. Neither failing
   makes the delete fail or is said: a stale star is dropped at the next change in that folder anyway; a mark that could not
   be taken back is a known limit. The tagger's rating stays: it belongs to the file by size and time.
3. **Only what is shown is deleted:** the session's `DeleteAsync(items)` takes only items that are in the shown list when
   the user confirms. What SFW mode or a filter hides is never deleted, also when it was selected a moment ago.
4. **The dialog** (`GalleryDeleteDialog.razor`, built like `DeletePicturesDialog`):
   - title "Move to the Recycle Bin?"; text "12 pictures and 3 videos will be moved to the Recycle Bin." (one file: its
     name); buttons "Move to Recycle Bin" (danger) and "Cancel"; Enter does not confirm (the safe button has the focus).
   - while it works: "Moving 37 of 300…" and "Cancel" (stops before the next file);
   - afterwards, only if something is left: "3 files could not be moved to the Recycle Bin and are still in your
     gallery: a.png, b.png, c.png" (five names at most, then "and 12 more") with "Close". Nothing to say: it closes by itself.
   - A name SFW mode would hide cannot be in it (decision 3).
5. **Where Delete is:** a button "Delete…" (danger style) in the selection bar, off without a selection; key Delete on the
   grid for the selection; in the viewer the existing "Delete…" button and key Delete (`GalleryItem` implements
   `IDeletableItem`), asking in the main window as datasets do. The shared grid gets an optional callback for key Delete
   (and one for Ctrl+C, decision 8) if it has none; a page that passes none behaves exactly as before.
6. **After a delete from the viewer** the viewer moves on and says "{name} is in the Recycle Bin now." (not "is no longer in
   your gallery folders"): the session remembers what it moved in this session for that sentence.
7. **Show in Explorer:** a button "Show in Explorer" in the selection bar, off without a selection. One selected file:
   `ShowItemInFolderAsync(path)`. Several: one Explorer window per folder, with the first selected file of that folder
   selected. More than three folders: a dialog asks first ("Open 7 Explorer windows?", "Open" / "Cancel").
8. **Ctrl+C on the grid copies the selected files** as a file list, the way Explorer does, so that paste in Explorer copies
   them. `IClipboard` gets `Task<bool> SetFilesAsync(IReadOnlyList<string> paths)`:
   - inside Electron on Windows: a new `WindowsFileClipboard` helper writes `CF_HDROP` (a `DROPFILES` block with the paths
     as UTF-16) and "Preferred DropEffect" = copy, through `user32` / `kernel32` P/Invoke with a message-only window as the
     owner, retrying a busy clipboard a few times; false when it could not;
   - outside Electron (`NullClipboard`): false, and nothing is touched.
   - The bytes of the `DROPFILES` block come from a pure function with tests. **No test and no headless run ever calls the
     real clipboard:** it is the owner's, on his PC, while he works.
   - The page says what happened in a short note above the grid that goes at the next change: "12 files copied." /
     "The files could not be copied.". Without a selection Ctrl+C does nothing. Ctrl+C in a text box stays the text box's.
9. **A blurred picture (#89)** can be deleted, shown in Explorer and copied like any shown picture.
10. **No new package.** The P/Invoke code is Windows-only and guarded (`OperatingSystem.IsWindows()`), with no new warning.

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings, 0 errors), the tests named, commit, push.

### Task 1: deleting in the list and the session

- Decisions 1 to 3 and 6: `Services/Gallery/GalleryList.cs` (it gets `IRecycleBin` and `IGalleryMarks`), `GallerySession.cs`.
- Tests (`GalleryListTests`, `GallerySessionTests`) with a fake bin that really removes temp files and one that refuses some:
  moved files leave `Current` at once and one `Changed` is raised; refused ones stay and are returned; a cancel in the middle;
  a path that is not listed, and a folder, are never given to the bin; a look that began earlier brings no moved file back
  (the list's turn); the star and the mark go, and a failure of either does not fail the delete; an item that SFW mode or a
  filter hid between the selection and the confirm is not deleted; every fake `IGalleryList` in the tests gets the member.
- Check: the Gallery tests of the Electron project green.

### Task 2: the dialog, the bar, the keys, the viewer

- Decisions 4 to 6: `GalleryDeleteDialog.razor` (new), `GalleryPage.razor`, `GalleryItem.cs`, `SelectableGrid.razor`, `app.css`.
- Tests: the dialog's three states with exact texts and numbers (one file, pictures and videos, more than five failures);
  Enter does not confirm; key Delete on the grid and the button open it for the selection; nothing opens without a selection;
  the viewer's button and key open it for the open picture and the viewer says the new sentence after; another page's grid
  does not react to Delete (`SelectableGridTests`); the selection is empty after a delete, and what could not be deleted stays
  selected.

### Task 3: Show in Explorer

- Decision 7: `GalleryPage.razor`, a small pure helper for "which windows" (folders in the selection's order, the first
  selected file of each), with tests; the question above three folders; the fake `IDesktopShell` records the calls.

### Task 4: copy files

- Decision 8: `IClipboard.cs`, `WindowsFileClipboard.cs` (new), `SelectableGrid.razor` (Ctrl+C), `GalleryPage.razor`, DI.
- Tests: the `DROPFILES` bytes for one and several paths, with spaces and non-ASCII letters (compare with bytes written by
  hand from the Windows documentation's layout); the page calls `SetFilesAsync` with the selection's paths in order and
  shows each of the two notes; no call without a selection; Ctrl+C in the search box copies no files. The fake clipboard in
  the tests records; nothing reaches the real one.

### Task 5: headless check, documents

- The recipe of the issues before (read `…\scratchpad\g89\drive`, else `g78\drive`): the built exe from a copy of the build
  output, `DIFFUSIONNEXUS_STUDIO_DATA` set for that one process to a new scratch folder `…\scratchpad\g79`, generated
  pictures only, playwright-core. Never `dotnet run`, never an Electron window, never the owner's settings or folders.
- **Corrected on 2026-12-23: the headless app does NOT use the `Null…` stand-ins,** as this plan first said. `ElectronDetection.IsActive`
  is true of every build for Electron, so `ElectronRecycleBin`, `ElectronDesktopShell` and `ElectronClipboard` are registered. The
  calls to the bin and to Explorer go to Electron, which does not run, and end nowhere: every file "could not be moved". The file clipboard goes
  to Windows itself: the first check wrote over the owner's clipboard. Since then it asks for a window of Studio's first, which is
  tested with stand-ins only. **So no headless check presses Ctrl+C in the Gallery;** the two notes are left to the page's tests.
- **What the headless page can show:** the dialog in its states;
  that with a bin that is not there every file "could not be moved" and stays, with the right numbers and names; the buttons' and keys'
  on/off states; the Explorer question above three folders; that nothing on disk changed
  (compare a listing before and after). Say plainly in the report and in the design's "As built" that the real Recycle Bin,
  Explorer and clipboard were never exercised, only their fakes in the tests.
- Screenshots (generated pictures) into `…\scratchpad\g79\shots`: the dialog before, while and after; the selection bar.
- Documents: `CLAUDE.md` (the Gallery: deleting through the list, what goes with a file, the keys; the grid's two optional
  callbacks; the clipboard's file list), and in the milestone design an "As built" section for #79 with the old-app table
  (deleted for good there; a tile dropped although its file stayed) and the known limits.

## Known limits to write down (not to solve)

- The real Recycle Bin, Explorer and clipboard are only reached inside the Electron window; no automated check covers them.
- A file on a drive without a Recycle Bin (some network drives, some removable media) is refused, not deleted for good.
- A mark that could not be taken back when its file was deleted would count for a later file of the same name.
- Moving many files takes one call per file; 300 files take some seconds, shown as progress.

## Out of scope

Deleting for good; undo; moving or renaming files; "Send to"; drag out (#81); add to dataset (#80); any change to datasets'
delete; the Image Editor.

## Rules for the builder

- Work only in the worktree of this branch. Commit and push after each task (`gh auth switch --user Into-The-Latent` right
  before every push). No pull request, no merge.
- Never run a check on the owner's settings, library, datasets or gallery folders; never read or write
  `%LocalAppData%\DiffusionNexus.Studio` or `%LocalAppData%\DiffusionNexus`. **Never write to the real clipboard and never
  move anything to the real Recycle Bin**, in tests or by hand. Stop only processes you started, by process id.
- No new package. FluentAssertions stays 7.2.2.
- A script over about 6,000 characters or with a double backslash goes into a file first. Read a file with the Read tool before
  you Edit or Write it. Never Read a file in the same step as the command that makes it.
- When the plan does not fit the code, stop and report instead of improvising.
