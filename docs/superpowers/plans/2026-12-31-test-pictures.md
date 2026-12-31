# Test pictures while it trains

**Goal:** the test pictures AI-Toolkit makes during a training stand side by side on the Train step, while it runs and afterwards.

**Why:** they are how one sees that a training is good, or that it went too far. Today only "Add to my LoRAs…" shows some of them, and only of steps whose file still exists: AI-Toolkit deletes older files and keeps the pictures.

**Spec:** `docs/superpowers/specs/2026-12-31-road-to-training.md`, row 2, and `2026-12-31-train-with-ai-toolkit-design.md`. It builds on #147, #149 and #151. Nothing here asks AI-Toolkit for anything new: the pictures are read from
the folder that was noted at the start, so it also works when AI-Toolkit is off.

## Decided

- **Where:** a button "Test pictures" in the training's row opens a table below that row, in the page. Not in a dialog: the image viewer lies below dialogs. One training at a time.
- **How it lies:** a column for each step, the newest first as in "Add to my LoRAs…", a row for each prompt with its text in front. The prompt column stays in place when the table is scrolled sideways.
- **Step 0** is the model before it learned: "Before".
- **A click opens the image viewer** (`ViewerLink`), in the order of the table. No viewer of its own.
- **Below a step's name:** "Add…" when its file is there (it opens "Add to my LoRAs…" with that step chosen), "In your LoRAs" when it was added, else "no file": the older files are deleted.
- **It follows the training:** whenever the list draws itself after a look at AI-Toolkit (every 5 seconds while one runs, on Refresh of the focus), the folder is read again, off the page's thread, one read at a time. What is the same stays the same instance, so an open
  viewer keeps its picture.
- **What cannot be told is said:** a folder that cannot be read keeps the pictures that were known.
- No marks, no ratings, no deleting: the pictures are AI-Toolkit's.

## Tasks

1. **Core:** `TrainingOutput.Tests`, a list of `TestStep(int Step, IReadOnlyList<TestPicture> Pictures, SavedStep? Saved)` in the order of the steps, also of steps without a file and while only half a pair is there. Check: `TrainingOutputTests`.
2. **Page:** `TestPictureItem` (an `IViewerItem`), `TestPictures.razor`, the button in `TrainingList.razor`, `TrainedDialog` with the step to begin with, CSS. The row's buttons get a line of their own. Check: `TestPicturesTests`, and a look at 1,400 and 1,000 px.
3. **Documents:** CLAUDE.md, the design's "As built", the road map. Whole suite, PR, three review rounds.

## Review focus

- A picture that is being written while it is read.
- A new step that arrives while the viewer is open.
- Many steps (60) with many prompts (10).
- A version that SFW mode hides while its pictures are open.
