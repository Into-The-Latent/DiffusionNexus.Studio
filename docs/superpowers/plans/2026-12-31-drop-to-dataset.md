# Drop pictures, get a dataset with captions

**Goal:** pictures dropped on the Datasets page become a new dataset, with captions, and checked, after one dialog.

**Why:** "I want to throw images in, I want to get captions out" (the owner). Every step exists; nobody leads through them. Road map: "One drop for everything".

**Spec:** `docs/superpowers/specs/2026-12-31-road-to-training.md`, `2026-12-14-datasets-design.md`, `2026-12-27-engine-captions-design.md`, `2026-12-30-dataset-pre-check-design.md`.

## Decided

- **Where:** the whole Datasets page takes files, folders and ZIP files from Explorer (`DropArea`), also while it is empty. Nothing happens on a drop while a dialog is open or no dataset folder is known.
- **One dialog, "New dataset":** the one that is there (`NewDatasetDialog`), with what was dropped in a line, a name proposed from a single dropped folder or ZIP file, and two ticks below:
  - **"Write a caption for every picture without one"**, on, with the style as the caption dialog was left ("As last time: …") and a box for the trigger word. Only when the engine can write right now. Else one sentence says why there is no tick, and the page opens at the Captions
    step, whose panel leads on.
  - **"Then check the set"**, on, below the first and only with it.
- **Nothing starts that the dialog did not say.** The click on "Create" is the user's word for both.
- **No second way for anything.** The files are added by `AddPicturesDialog` (captions of the same name come along, the originals stay). The captions are started by `VersionView`, through the same method as "Write captions…", so a full card asks as ever. The check
  is `IDatasetChecks`. A training that runs is said in the dialog (`TrainingRunsNote`).
- **What is to be done with the new version goes over in `NewSetErrand`** (scoped, one per window), not in the address: a reload must not write captions again. It is taken once, by the view of exactly that version, also when SFW mode hides it first and the user switches later.
- **The check begins when the captions are done and the version is still open.** When the user has stopped the captions or left the dataset it does not. The tagger is used only when it is there: its download is a question, and nobody would see it. The page stays where it is, because the user may be typing.
- **When nothing could be added** the dataset is there and empty, the page says what went wrong, and nothing is written.

## Out of scope

Dropping on a card of the list (it would have to say which version), a progress of all steps in one bar, starting a training.

## Tasks

1. **`DatasetNames.Proposed(paths, taken)`** (Core): the name of a single folder or ZIP file, made free with " 2", " 3", …; empty for anything else and for a name no folder can have. Check: `DatasetNamesTests`.
2. **`NewSetErrand`** (`Services/Datasets/`): `Leave(folder, NewSetTask)`, `Take(folder)`: once, and only for that folder. `NewSetTask(string Said, string? Problem, CaptionWish? Wish, bool ThenCheck)`. Check: its tests.
3. **`FilledDatasetDialog`**: `NewDatasetDialog` (with a proposed name and content of its own below) and then `AddPicturesDialog`; leaves the errand and says where to go. Check: page tests over a real folder: name, ticks, engine not there, NSFW, nothing to add, Cancel.
4. **`DatasetsPage`**: the drop area, and the words on the empty page. Check: page tests; the look in the browser.
5. **`VersionView`** takes the errand: says what was added, starts the captions, and the check after them. Check: page tests with the writer and the checks the test plays: once only, not after a stop, not for another version.
6. CLAUDE.md, road map, "As built" in the datasets design.
